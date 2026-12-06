using System.Buffers.Binary;

namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     Builds synthetic struct stat buffers for the pure layout tests of the Linux and macOS primitives.
/// </summary>
/// <remarks>
///     Every 8-byte slot of a buffer starts with its own small sentinel, so a field read at a wrong offset reads a
///     sentinel instead of the value the test wrote, and the test fails. Each layout test then writes the fields its
///     layout places, little-endian as on every supported architecture. The values are chosen so that every field the
///     primitives read is distinct: a multi-byte length, a link count other than one, and times with nanoseconds.
/// </remarks>
internal static class StatLayouts
{
    /// <summary>The st_dev value written into Linux buffers.</summary>
    public const ulong Device = 0x0102_0304_0506_0708;

    /// <summary>The st_ino value written into every buffer.</summary>
    public const ulong Inode = 0x1112_1314_1516_1718;

    /// <summary>The st_mode value: a regular file with permissions 0644.</summary>
    public const int Mode = 0x81A4;

    /// <summary>The st_nlink value.</summary>
    public const long Links = 3;

    /// <summary>The st_size value, longer than 32 bits.</summary>
    public const long Size = 0x0001_2345_6789;

    /// <summary>The st_mtim seconds.</summary>
    public const long ModifySeconds = 1_600_000_000;

    /// <summary>The st_mtim nanoseconds.</summary>
    public const long ModifyNanoseconds = 123_456_789;

    /// <summary>The st_ctim seconds.</summary>
    public const long ChangeSeconds = 1_700_000_000;

    /// <summary>The st_ctim nanoseconds.</summary>
    public const long ChangeNanoseconds = 987_654_321;

    /// <summary>
    ///     Gets the fields a correct Linux parser reports for a buffer written with <see cref="WriteLinuxCommon"/> and
    ///     the layout's st_mode and st_nlink.
    /// </summary>
    public static PosixPrimitives.StatResult Expected { get; } = new(
        Mode,
        Device,
        Inode,
        Links,
        (ChangeSeconds * 1_000_000_000) + ChangeNanoseconds,
        Size,
        (ModifySeconds * 1_000_000_000) + ModifyNanoseconds);

    /// <summary>
    ///     Creates a buffer whose 8-byte slots each hold their own sentinel (0x5E5E0000 plus the slot index).
    /// </summary>
    /// <param name="length">The buffer length in bytes, a multiple of 8.</param>
    /// <returns>The buffer.</returns>
    public static byte[] Sentinels(int length)
    {
        var buffer = new byte[length];
        for (var slot = 0; slot < length / 8; slot++)
        {
            Write64(buffer, slot * 8, 0x5E5E_0000 + slot);
        }

        return buffer;
    }

    /// <summary>
    ///     Writes the fields at the offsets the Linux x64 and Arm64 layouts share: st_dev @0, st_ino @8, st_size @48,
    ///     st_mtim @88, and st_ctim @104.
    /// </summary>
    /// <param name="buffer">The buffer.</param>
    public static void WriteLinuxCommon(byte[] buffer)
    {
        Write64(buffer, 0, unchecked((long)Device));
        Write64(buffer, 8, unchecked((long)Inode));
        Write64(buffer, 48, Size);
        Write64(buffer, 88, ModifySeconds);
        Write64(buffer, 96, ModifyNanoseconds);
        Write64(buffer, 104, ChangeSeconds);
        Write64(buffer, 112, ChangeNanoseconds);
    }

    /// <summary>
    ///     Writes a little-endian 64-bit value.
    /// </summary>
    /// <param name="buffer">The buffer.</param>
    /// <param name="offset">The offset.</param>
    /// <param name="value">The value.</param>
    public static void Write64(byte[] buffer, int offset, long value) =>
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(offset), value);

    /// <summary>
    ///     Writes a little-endian 32-bit value.
    /// </summary>
    /// <param name="buffer">The buffer.</param>
    /// <param name="offset">The offset.</param>
    /// <param name="value">The value.</param>
    public static void Write32(byte[] buffer, int offset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset), value);

    /// <summary>
    ///     Writes a little-endian 16-bit value.
    /// </summary>
    /// <param name="buffer">The buffer.</param>
    /// <param name="offset">The offset.</param>
    /// <param name="value">The value.</param>
    public static void Write16(byte[] buffer, int offset, short value) =>
        BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(offset), value);
}
