using System;

namespace Mapify.Core
{
    public enum DetourEntryKind
    {
        /// <summary>The entry is not one of the x86-64 jumps that Harmony's MonoMod.Core writes.</summary>
        None,
        /// <summary><c>jmp rel32</c> (E9): five bytes, target relative to the next instruction.</summary>
        Relative,
        /// <summary><c>jmp [rip+0]</c> followed by the absolute target (FF 25 00000000 + 8 bytes).</summary>
        AbsoluteInline,
        /// <summary><c>jmp [rip+disp32]</c> (FF 25): the target is read from a separately allocated cell.</summary>
        Indirect,
    }

    public enum DetourHealth
    {
        Healthy,
        /// <summary>A patched method's entry holds no detour, so its patches do not run.</summary>
        NotDetoured,
        /// <summary>The indirect jump reads unmapped memory: the method faults on its first instruction.</summary>
        CellUnreadable,
        /// <summary>The jump target is not committed executable memory.</summary>
        TargetNotExecutable,
    }

    /// <summary>Native memory queries needed to assess a detour. Implemented per platform.</summary>
    public interface IDetourMemory
    {
        bool IsReadable(long address, int size);
        bool IsExecutable(long address);
        long ReadInt64(long address);
    }

    /// <summary>
    ///     The first instruction of a patched method. Harmony 2.3 (MonoMod.Core) overwrites the
    ///     native entry of a patched method with one of three x86-64 jumps. Only the indirect
    ///     form reads memory outside the method: if that cell is unmapped, the method faults at
    ///     native offset 0 and Mono reports a NullReferenceException at <c>+ 0x00000</c>.
    /// </summary>
    public readonly struct DetourEntry
    {
        public const int MaxLength = 14;

        public DetourEntryKind Kind { get; }
        public long EntryAddress { get; }
        /// <summary>Jump target for the relative and inline forms; zero otherwise.</summary>
        public long Target { get; }
        /// <summary>Address of the target cell for the indirect form; zero otherwise.</summary>
        public long Cell { get; }

        private DetourEntry(DetourEntryKind kind, long entryAddress, long target, long cell)
        {
            Kind = kind;
            EntryAddress = entryAddress;
            Target = target;
            Cell = cell;
        }

        /// <param name="code">At least the first <see cref="MaxLength" /> bytes at the method's native entry.</param>
        public static DetourEntry Decode(byte[] code, long entryAddress)
        {
            if (code == null) throw new ArgumentNullException(nameof(code));
            if (code.Length >= 5 && code[0] == 0xE9)
                return new DetourEntry(DetourEntryKind.Relative, entryAddress, entryAddress + 5 + BitConverter.ToInt32(code, 1), 0);
            if (code.Length >= 6 && code[0] == 0xFF && code[1] == 0x25)
            {
                int displacement = BitConverter.ToInt32(code, 2);
                if (displacement == 0 && code.Length >= MaxLength)
                    return new DetourEntry(DetourEntryKind.AbsoluteInline, entryAddress, BitConverter.ToInt64(code, 6), 0);
                if (displacement != 0)
                    return new DetourEntry(DetourEntryKind.Indirect, entryAddress, 0, entryAddress + 6 + displacement);
            }
            return new DetourEntry(DetourEntryKind.None, entryAddress, 0, 0);
        }

        /// <summary>Checks the memory the jump depends on. Reads the cell only after it is known to be readable.</summary>
        public DetourHealth Assess(IDetourMemory memory, out long target)
        {
            if (memory == null) throw new ArgumentNullException(nameof(memory));
            target = Target;
            switch (Kind)
            {
                case DetourEntryKind.Relative:
                case DetourEntryKind.AbsoluteInline:
                    return memory.IsExecutable(target) ? DetourHealth.Healthy : DetourHealth.TargetNotExecutable;
                case DetourEntryKind.Indirect:
                    if (!memory.IsReadable(Cell, sizeof(long))) return DetourHealth.CellUnreadable;
                    target = memory.ReadInt64(Cell);
                    return memory.IsExecutable(target) ? DetourHealth.Healthy : DetourHealth.TargetNotExecutable;
                default:
                    return DetourHealth.NotDetoured;
            }
        }

        public override string ToString() => Kind switch
        {
            DetourEntryKind.Relative => $"jmp rel32 -> 0x{Target:x}",
            DetourEntryKind.AbsoluteInline => $"jmp [rip] -> 0x{Target:x}",
            DetourEntryKind.Indirect => $"jmp [0x{Cell:x}]",
            _ => "no detour",
        };
    }
}
