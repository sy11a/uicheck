using System.Runtime.InteropServices;

namespace Uicheck.Cli;

// The buffer of the call that reads the owner of a path: the kernel fills the first
// bytes of it, and the owner of the path is at the offset 20 of it (struct statx of
// Linux).
[StructLayout(LayoutKind.Explicit, Size = 256)]
internal struct StatxBuffer
{
    // The mask of the fields that the call filled: the bit 0x8 is the owner.
    [FieldOffset(0)]
    public uint Mask;

    // The owner of the path.
    [FieldOffset(20)]
    public uint Uid;

    // The type and the mode of the path: the bit 0x1 of the mask is the type.
    [FieldOffset(28)]
    public ushort Mode;
}
