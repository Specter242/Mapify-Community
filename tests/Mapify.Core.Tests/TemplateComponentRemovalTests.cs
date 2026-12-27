using Mapify.Core;

public class TemplateComponentRemovalTests
{
    private class Stock { }
    private class ModBase { }
    private class ModHelper : ModBase { }
    private class StockHelper : ModBase { }
    private class ModDependent { }
    private class ModTop { }
    private sealed class Component
    {
        public Component(Type type) => Type = type;
        public Type Type { get; }
        public bool Alive = true;
    }

    private static void Strip(Component[] components, Dictionary<Type, Type[]> requirements, List<Type> removed,
        List<Exception> errors, Action<Component> destroy = null) =>
        TemplateComponentRemoval.Remove(components, c => c.Type, c => c.Type != typeof(Stock) && c.Type != typeof(StockHelper),
            t => requirements.TryGetValue(t, out var types) ? types : Array.Empty<Type>(), c => c.Alive,
            destroy ?? (c => c.Alive = false), c => removed.Add(c.Type), (_, error) => errors.Add(error));

    [Fact]
    public void RemovesOnlyModComponentsFromTheSuppliedObject()
    {
        var stock = new Component(typeof(Stock));
        var mod = new Component(typeof(ModHelper));
        var unrelated = new Component(typeof(ModHelper));
        var removed = new List<Type>(); var errors = new List<Exception>();
        Strip(new[] { stock, mod }, new(), removed, errors);
        Assert.True(stock.Alive); Assert.True(unrelated.Alive); Assert.False(mod.Alive);
        Assert.Equal(new[] { typeof(ModHelper) }, removed); Assert.Empty(errors);
    }

    [Fact]
    public void RemovesDependentsBeforeRequiredBaseTypesRegardlessOfInputOrder()
    {
        var components = new[] { new Component(typeof(ModHelper)), new Component(typeof(ModDependent)), new Component(typeof(ModTop)) };
        var removed = new List<Type>(); var errors = new List<Exception>();
        Strip(components, new() { [typeof(ModDependent)] = new[] { typeof(ModBase) }, [typeof(ModTop)] = new[] { typeof(ModDependent) } }, removed, errors);
        Assert.Equal(new[] { typeof(ModTop), typeof(ModDependent), typeof(ModHelper) }, removed);
        Assert.Empty(errors);
    }

    [Fact]
    public void FailureLeavesRequirementsAliveButDoesNotStopIndependentRemoval()
    {
        var components = new[] { new Component(typeof(ModHelper)), new Component(typeof(ModDependent)), new Component(typeof(ModTop)) };
        var removed = new List<Type>(); var errors = new List<Exception>();
        Strip(components, new() { [typeof(ModDependent)] = new[] { typeof(ModBase) } }, removed, errors,
            c => { if (c.Type == typeof(ModDependent)) throw new InvalidOperationException("mod teardown failed"); c.Alive = false; });
        Assert.True(components[0].Alive); Assert.True(components[1].Alive); Assert.False(components[2].Alive);
        Assert.Equal(new[] { typeof(ModTop) }, removed); Assert.NotEmpty(errors);
    }

    [Fact]
    public void TeardownExceptionAfterNativeDestructionStillCountsTheRemoval()
    {
        var removed = new List<Type>(); var errors = new List<Exception>();
        Strip(new[] { new Component(typeof(ModHelper)), new Component(typeof(ModTop)) }, new(), removed, errors,
            c => { c.Alive = false; if (c.Type == typeof(ModHelper)) throw new InvalidOperationException("OnDestroy"); });
        Assert.Equal(2, removed.Count); Assert.Single(errors);
    }

    [Fact]
    public void CyclesAndPreservedDependentsAreReportedWithoutDestruction()
    {
        var components = new[] { new Component(typeof(ModHelper)), new Component(typeof(ModDependent)), new Component(typeof(Stock)), new Component(typeof(ModTop)) };
        var removed = new List<Type>(); var errors = new List<Exception>();
        Strip(components, new() { [typeof(ModHelper)] = new[] { typeof(ModDependent) }, [typeof(ModDependent)] = new[] { typeof(ModBase) },
            [typeof(Stock)] = new[] { typeof(ModTop) } }, removed, errors);
        Assert.All(components, c => Assert.True(c.Alive)); Assert.Empty(removed); Assert.Equal(3, errors.Count);
    }

    [Fact]
    public void AlreadyDestroyedComponentsAndTeardownSideEffectsAreSkipped()
    {
        var first = new Component(typeof(ModHelper)) { Alive = false };
        var second = new Component(typeof(ModDependent)); var third = new Component(typeof(ModTop));
        var removed = new List<Type>(); var errors = new List<Exception>();
        Strip(new[] { first, second, third }, new(), removed, errors, c => { c.Alive = false; third.Alive = false; });
        Assert.Equal(new[] { typeof(ModDependent) }, removed); Assert.Empty(errors);
    }

    [Fact]
    public void SilentNativeRefusalIsReported()
    {
        var removed = new List<Type>(); var errors = new List<Exception>();
        Strip(new[] { new Component(typeof(ModHelper)) }, new(), removed, errors, _ => { });
        Assert.Empty(removed); Assert.Single(errors);
    }
    [Fact]
    public void PreservedAlternativeProviderDoesNotKeepAnUnneededModComponent()
    {
        var stock = new Component(typeof(Stock)); var provider = new Component(typeof(StockHelper));
        var mod = new Component(typeof(ModHelper));
        var removed = new List<Type>(); var errors = new List<Exception>();
        Strip(new[] { stock, provider, mod }, new() { [typeof(Stock)] = new[] { typeof(ModBase) } }, removed, errors);
        Assert.True(stock.Alive); Assert.True(provider.Alive); Assert.False(mod.Alive);
        Assert.Single(removed); Assert.Empty(errors);
    }

    [Fact]
    public void PreservedDependentKeepsItsLastProviderWhenDuplicatesExist()
    {
        var stock = new Component(typeof(Stock)); var first = new Component(typeof(ModHelper)); var second = new Component(typeof(ModHelper));
        var removed = new List<Type>(); var errors = new List<Exception>();
        Strip(new[] { stock, first, second }, new() { [typeof(Stock)] = new[] { typeof(ModBase) } }, removed, errors);
        Assert.True(stock.Alive); Assert.False(first.Alive); Assert.True(second.Alive);
        Assert.Single(removed); Assert.Single(errors);
    }
}
