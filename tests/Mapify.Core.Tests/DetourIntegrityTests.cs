using Mapify.Core;

public class DetourIntegrityTests
{
    private const long Entry = 0x7f8dc920;

    private sealed class FakeMemory : IDetourMemory
    {
        public readonly Dictionary<long, long> Cells = new Dictionary<long, long>();
        public readonly HashSet<long> Executable = new HashSet<long>();
        public readonly List<long> Reads = new List<long>();

        public bool IsReadable(long address, int size) => Cells.ContainsKey(address);
        public bool IsExecutable(long address) => Executable.Contains(address);

        public long ReadInt64(long address)
        {
            Reads.Add(address);
            return Cells[address];
        }
    }

    private static byte[] Code(params byte[] prefix)
    {
        var code = new byte[DetourEntry.MaxLength];
        Array.Fill(code, (byte)0xCC);
        prefix.CopyTo(code, 0);
        return code;
    }

    private static byte[] Relative(long from, long to) =>
        Code(new byte[] { 0xE9 }.Concat(BitConverter.GetBytes((int)(to - (from + 5)))).ToArray());

    private static byte[] Indirect(long from, long cell) =>
        Code(new byte[] { 0xFF, 0x25 }.Concat(BitConverter.GetBytes((int)(cell - (from + 6)))).ToArray());

    private static byte[] AbsoluteInline(long to) =>
        Code(new byte[] { 0xFF, 0x25, 0, 0, 0, 0 }.Concat(BitConverter.GetBytes(to)).ToArray());

    [Fact]
    public void DecodesTheRelativeJump()
    {
        DetourEntry entry = DetourEntry.Decode(Relative(Entry, Entry - 0x1000), Entry);

        Assert.Equal(DetourEntryKind.Relative, entry.Kind);
        Assert.Equal(Entry - 0x1000, entry.Target);
    }

    [Fact]
    public void DecodesTheIndirectJumpCellBelowAndAboveTheEntry()
    {
        foreach (long cell in new[] { Entry - 0x7000_0000L, Entry + 0x10_0000L })
        {
            DetourEntry entry = DetourEntry.Decode(Indirect(Entry, cell), Entry);
            Assert.Equal(DetourEntryKind.Indirect, entry.Kind);
            Assert.Equal(cell, entry.Cell);
        }
    }

    [Fact]
    public void DecodesTheInlineAbsoluteJump()
    {
        DetourEntry entry = DetourEntry.Decode(AbsoluteInline(0x1_2345_6780L), Entry);

        Assert.Equal(DetourEntryKind.AbsoluteInline, entry.Kind);
        Assert.Equal(0x1_2345_6780L, entry.Target);
    }

    [Fact]
    public void OrdinaryPrologueIsNotADetour()
    {
        // sub rsp, 0x28: what Mono emits for an unpatched method.
        DetourEntry entry = DetourEntry.Decode(Code(0x48, 0x83, 0xEC, 0x28), Entry);

        Assert.Equal(DetourEntryKind.None, entry.Kind);
        Assert.Equal(DetourHealth.NotDetoured, entry.Assess(new FakeMemory(), out _));
    }

    [Fact]
    public void UnmappedCellIsReportedWithoutReadingIt()
    {
        var memory = new FakeMemory();
        DetourEntry entry = DetourEntry.Decode(Indirect(Entry, Entry + 0x2000), Entry);

        Assert.Equal(DetourHealth.CellUnreadable, entry.Assess(memory, out _));
        Assert.Empty(memory.Reads);
    }

    [Fact]
    public void ReadableCellLeadsToTheReplacement()
    {
        const long replacement = 0x2_0000_1000L;
        var memory = new FakeMemory();
        memory.Cells[Entry + 0x2000] = replacement;
        memory.Executable.Add(replacement);
        DetourEntry entry = DetourEntry.Decode(Indirect(Entry, Entry + 0x2000), Entry);

        Assert.Equal(DetourHealth.Healthy, entry.Assess(memory, out long target));
        Assert.Equal(replacement, target);
    }

    [Fact]
    public void CellPointingAtFreedCodeIsReported()
    {
        var memory = new FakeMemory();
        memory.Cells[Entry + 0x2000] = 0x2_0000_1000L;
        DetourEntry entry = DetourEntry.Decode(Indirect(Entry, Entry + 0x2000), Entry);

        Assert.Equal(DetourHealth.TargetNotExecutable, entry.Assess(memory, out _));
    }

    [Fact]
    public void DirectJumpsNeedAnExecutableTarget()
    {
        var memory = new FakeMemory();
        memory.Executable.Add(Entry - 0x1000);

        Assert.Equal(DetourHealth.Healthy, DetourEntry.Decode(Relative(Entry, Entry - 0x1000), Entry).Assess(memory, out _));
        Assert.Equal(DetourHealth.TargetNotExecutable, DetourEntry.Decode(AbsoluteInline(0x1234_5000L), Entry).Assess(memory, out _));
    }

    [Fact]
    public void TruncatedCodeIsNotDecodedAsAJump()
    {
        Assert.Equal(DetourEntryKind.None, DetourEntry.Decode(new byte[] { 0xE9, 0, 0 }, Entry).Kind);
        Assert.Equal(DetourEntryKind.None, DetourEntry.Decode(new byte[] { 0xFF, 0x25, 0, 0, 0, 0 }, Entry).Kind);
    }
}

public class HarvestGatePolicyTests
{
    [Fact]
    public void SignGeneratorStartIsNotGated()
    {
        Assert.True(HarvestGatePolicy.IsExempt("DV.Signs.SignGenerator", "Start"));
        Assert.Contains("RailwaySafetyGadgets", HarvestGatePolicy.ExemptionReason("DV.Signs.SignGenerator", "Start"));
    }

    [Theory]
    [InlineData("Awake")]
    [InlineData("Start")]
    [InlineData("OnDestroy")]
    public void TrainCarIsNotGated(string method)
    {
        // No harvested stock scene holds a TrainCar; other mods patch its Awake and Start.
        Assert.True(HarvestGatePolicy.IsExempt("TrainCar", method));
        Assert.Contains("ZCouplers", HarvestGatePolicy.ExemptionReason("TrainCar", method));
    }

    [Theory]
    [InlineData("DV.Signs.SignGenerator", "Awake")]
    [InlineData("DV.Signs.SignPlacer", "Start")] // places signs for every track in the scene
    [InlineData("CouplingScanner", "Start")] // stock buffer stops in the railway and far scenes
    [InlineData("TrainCarColliders", "Start")]
    [InlineData("Signs.SignGenerator", "Start")]
    [InlineData(null, "Start")]
    [InlineData("DV.Signs.SignGenerator", null)]
    public void OtherMethodsStayGated(string type, string method)
    {
        Assert.False(HarvestGatePolicy.IsExempt(type, method));
    }
}

public class DetourLoadPolicyTests
{
    [Fact]
    public void NoBrokenDetourNeverBlocks()
    {
        Assert.Null(DetourLoadPolicy.Blocker(Array.Empty<string>()));
        Assert.Null(DetourLoadPolicy.Blocker(new[] { "", null! }));
    }

    [Fact]
    public void BrokenDetoursBlockWithTheirNamesAndARestart()
    {
        // Four detours remain unresolved after a rebuild.
        string reason = DetourLoadPolicy.Blocker(new[]
        {
            "TrainCar.Start", "CarsSaveManager.GetCarSaveData", "TrainCar.Awake", "CarsSaveManager.InstantiateCarFromSavegame", "TrainCar.Awake",
        })!;
        Assert.Contains("CarsSaveManager.GetCarSaveData, CarsSaveManager.InstantiateCarFromSavegame, TrainCar.Awake, TrainCar.Start", reason);
        Assert.Contains("no car can be built", reason);
        Assert.EndsWith("Restart Derail Valley, then load the save again.", reason);
        Assert.DoesNotContain("no car can be built", DetourLoadPolicy.Blocker(new[] { "DV.Signs.SignGenerator.Start" })!);
    }
}
