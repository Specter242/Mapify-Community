using Mapify.Core;

public class TemplateRegistryTests
{
    private sealed class Thing
    {
        public Thing(string name) => Name = name;
        public string Name { get; }
        public bool Destroyed { get; set; }
    }

    private static Thing Copy(Thing source) => new Thing(source.Name + " (copy)");

    [Fact]
    public void SharedAssetIsRegisteredAsAnOwnedCopy()
    {
        var registry = new TemplateRegistry<int, Thing>();
        var asset = new Thing("turntable sound prefab");
        int copies = 0;

        Thing template = registry.Register(1, asset, true, source => { copies++; return Copy(source); });

        Assert.NotSame(asset, template);
        Assert.Same(template, registry[1]);
        Assert.False(registry.IsTemplate(asset));
        Assert.Equal(1, copies);
    }

    [Fact]
    public void SceneObjectIsRegisteredDirectly()
    {
        var registry = new TemplateRegistry<int, Thing>();
        var sceneObject = new Thing("control panel");

        Assert.Same(sceneObject, registry.Register(1, sceneObject, false, Copy));
        Assert.True(registry.IsTemplate(sceneObject));
    }

    [Fact]
    public void FirstTemplateWinsWithoutCopyingLaterSources()
    {
        var registry = new TemplateRegistry<int, Thing>();
        var first = new Thing("first");
        registry.Register(1, first, false, Copy);

        Thing ignored = registry.Register(1, new Thing("second asset"), true,
            _ => throw new InvalidOperationException("A duplicate key must not copy its source"));

        Assert.Null(ignored);
        Assert.Same(first, registry[1]);
        Assert.Equal(1, registry.Count);
    }

    [Fact]
    public void ClearingNeverDestroysTheSharedAsset()
    {
        var registry = new TemplateRegistry<int, Thing>();
        var asset = new Thing("shared prefab");
        var sceneObject = new Thing("scene template");
        Thing copy = registry.Register(1, asset, true, Copy);
        registry.Register(2, sceneObject, false, Copy);

        IReadOnlyList<Exception> failures = registry.Clear(t => !t.Destroyed, t => t.Destroyed = true);

        Assert.Empty(failures);
        Assert.False(asset.Destroyed);
        Assert.True(copy.Destroyed);
        Assert.True(sceneObject.Destroyed);
        Assert.Equal(0, registry.Count);
    }

    [Fact]
    public void TemplatesAlreadyDestroyedWithTheirSceneAreSkipped()
    {
        var registry = new TemplateRegistry<int, Thing>();
        var unloaded = new Thing("destroyed by scene unload") { Destroyed = true };
        registry.Register(1, unloaded, false, Copy);
        int destroyCalls = 0;

        registry.Clear(t => !t.Destroyed, _ => destroyCalls++);

        Assert.Equal(0, destroyCalls);
        Assert.Equal(0, registry.Count);
    }

    [Fact]
    public void FailedDestructionDoesNotLeaveTemplatesBehind()
    {
        var registry = new TemplateRegistry<int, Thing>();
        var failing = new Thing("failing");
        var other = new Thing("other");
        registry.Register(1, failing, false, Copy);
        registry.Register(2, other, false, Copy);

        IReadOnlyList<Exception> failures = registry.Clear(_ => true, t =>
        {
            if (t == failing) throw new InvalidOperationException("destroy failed");
            t.Destroyed = true;
        });

        Assert.Single(failures);
        Assert.True(other.Destroyed);
        Assert.Equal(0, registry.Count);
        Assert.Same(other, registry.Register(2, other, false, Copy));
    }

    [Fact]
    public void ACopyThatReturnsTheAssetIsRejected()
    {
        var registry = new TemplateRegistry<int, Thing>();
        var asset = new Thing("shared prefab");

        Assert.Throws<InvalidOperationException>(() => registry.Register(1, asset, true, source => source));
        Assert.Throws<InvalidOperationException>(() => registry.Register(1, asset, true, _ => null!));
        Assert.Equal(0, registry.Count);
    }
}
