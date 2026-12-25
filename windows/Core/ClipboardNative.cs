using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MdClip;

internal readonly record struct ClipboardStamp(uint Sequence, long Owner);
internal sealed record ClipboardEntry(uint Format, byte[] Bytes);
internal sealed class ClipboardWriteException(ClipboardStamp? stamp)
    : Exception("Die Windows-Zwischenablage konnte nicht vollständig geschrieben werden.")
{
    public ClipboardStamp? Stamp { get; } = stamp;
}

internal static class ClipboardNative
{
    internal const int MaxBytes = 64 * 1024 * 1024;
    internal const int MaxFormats = 128;
    internal const uint UnicodeText = 13;
    private const uint FormatBitmap = 2;
    private const uint FormatMetafile = 3;
    private const uint FormatPalette = 9;
    private const uint FormatEnhMetafile = 14;
    private const uint FormatDisplayBitmap = 0x82;
    private const uint FormatDisplayMetafile = 0x83;
    private const uint FormatDisplayEnhMetafile = 0x8e;
    private const uint MemoryMovable = 0x0002;
    private const uint ZeroInitialize = 0x0040;

    internal static uint HtmlFormat => RegisterFormat("HTML Format");
    internal static uint RtfFormat => RegisterFormat("Rich Text Format");

    internal static ClipboardStamp CurrentStamp() =>
        new(GetClipboardSequenceNumber(), GetClipboardOwner().ToInt64());

    internal static ClipboardStamp ReadStamp()
    {
        using var opened = Open(0);
        return CurrentStamp();
    }

    internal static ClipboardScope Open(nint owner)
    {
        var stopwatch = Stopwatch.StartNew();
        do
        {
            if (OpenClipboard(owner))
                return new ClipboardScope();
            Thread.Sleep(15);
        } while (stopwatch.ElapsedMilliseconds < 400);
        throw new ClipException(1, "Die Windows-Zwischenablage ist belegt oder nicht erreichbar.");
    }

    internal static uint[] Enumerate()
    {
        var formats = new List<uint>();
        uint format = 0;
        while (formats.Count <= MaxFormats)
        {
            Marshal.SetLastPInvokeError(0);
            format = EnumClipboardFormats(format);
            if (format == 0)
            {
                if (Marshal.GetLastPInvokeError() != 0)
                    throw new ClipException(1, "Die Formate der Windows-Zwischenablage konnten nicht ermittelt werden.");
                break;
            }
            formats.Add(format);
        }
        return formats.ToArray();
    }

    internal static bool IsReproducible(uint format)
    {
        if (format is >= 1 and <= 17)
            return true;
        if (format is 0x81 or FormatDisplayBitmap or FormatDisplayMetafile or FormatDisplayEnhMetafile)
            return true;
        if (format < 0xc000 || format > 0xffff)
            return false;
        var name = new StringBuilder(256);
        if (GetClipboardFormatName(format, name, name.Capacity) == 0)
            return false;
        // Diese Formate können COM-Objekte, aktive Lieferanten, Prozess-IDs oder
        // Verweise auf temporäre Dateien enthalten, die eine Bytekopie nicht erhält.
        return !UnsupportedRegisteredFormats.Contains(name.ToString());
    }

    private static readonly HashSet<string> UnsupportedRegisteredFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        "DataObject", "Ole Private Data", "ObjectLink", "OwnerLink", "Link Source",
        "Link Source Descriptor", "Embedded Object", "Embed Source", "FileContents",
        "FileGroupDescriptor", "FileGroupDescriptorW", "Shell IDList Array",
        "OleDraw", "Ole Clipboard Data", "InShellDragLoop",
    };

    internal static byte[]? Read(uint format, int remaining)
    {
        if (!IsClipboardFormatAvailable(format))
            return null;
        var handle = GetClipboardData(format);
        if (handle == 0)
            throw new UnreadableClipboardFormatException();

        var bytes = format switch
        {
            FormatBitmap or FormatDisplayBitmap => ReadBitmap(handle, remaining),
            FormatMetafile or FormatDisplayMetafile => ReadMetafile(handle, remaining),
            FormatEnhMetafile or FormatDisplayEnhMetafile => ReadEnhMetafile(handle, remaining),
            FormatPalette => ReadPalette(handle, remaining),
            _ => ReadMemory(handle, remaining),
        };
        // Für GDI-Formate ist lesbarer Inhalt allein kein Nachweis, dass sich
        // der zugehörige Handle auf diesem System wieder erstellen lässt.
        if (IsGraphic(format))
        {
            try
            {
                using var restored = Allocate(new ClipboardEntry(format, bytes));
            }
            catch (ClipboardWriteException)
            {
                throw new UnreadableClipboardFormatException();
            }
        }
        return bytes;
    }

    private static bool IsGraphic(uint format) => format is FormatBitmap or FormatDisplayBitmap or FormatMetafile or
        FormatDisplayMetafile or FormatEnhMetafile or FormatDisplayEnhMetafile or FormatPalette;

    private static byte[] ReadMemory(nint handle, int remaining)
    {
        var size = GlobalSize(handle);
        if (size > (nuint)remaining)
            throw new UnreadableClipboardFormatException();
        if (size == 0)
        {
            if ((GlobalFlags(handle) & 0x4000) != 0)
                return [];
            throw new UnreadableClipboardFormatException();
        }
        var address = GlobalLock(handle);
        if (address == 0)
            throw new UnreadableClipboardFormatException();
        try
        {
            var bytes = new byte[(int)size];
            Marshal.Copy(address, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private static byte[] ReadBitmap(nint handle, int remaining)
    {
        // Nur ein DDB lässt sich ohne DIB-Header, Farbmasken und Farbprofil
        // als Bitmap mit derselben geräteabhängigen Darstellung wiederherstellen.
        if (GetBitmapObject(handle, Marshal.SizeOf<DibSection>(), out var section) != Marshal.SizeOf<Bitmap>())
            throw new UnreadableClipboardFormatException();
        var bitmap = section.Bitmap;
        if (
            bitmap.Width <= 0 || bitmap.Height <= 0 || bitmap.WidthBytes <= 0 ||
            bitmap.Planes != 1 || bitmap.BitsPixel is not (1 or 4 or 8 or 16 or 24 or 32))
            throw new UnreadableClipboardFormatException();
        var size = (long)bitmap.WidthBytes * bitmap.Height;
        const int header = 4 * sizeof(int);
        if (remaining < header || size > remaining - header)
            throw new UnreadableClipboardFormatException();
        var bytes = new byte[header + (int)size];
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var address = pin.AddrOfPinnedObject();
            Marshal.WriteInt32(address, 0, bitmap.Width);
            Marshal.WriteInt32(address, 4, bitmap.Height);
            Marshal.WriteInt32(address, 8, bitmap.BitsPixel);
            Marshal.WriteInt32(address, 12, bitmap.WidthBytes);
            if (GetBitmapBits(handle, (int)size, address + header) != size)
                throw new UnreadableClipboardFormatException();
            return bytes;
        }
        finally
        {
            pin.Free();
        }
    }

    private static byte[] ReadMetafile(nint handle, int remaining)
    {
        int header = 3 * sizeof(int);
        if (GlobalSize(handle) < (nuint)Marshal.SizeOf<MetafilePict>())
            throw new UnreadableClipboardFormatException();
        var address = GlobalLock(handle);
        if (address == 0)
            throw new UnreadableClipboardFormatException();
        try
        {
            var picture = Marshal.PtrToStructure<MetafilePict>(address);
            var size = GetMetaFileBitsEx(picture.Handle, 0, 0);
            if (remaining < header || size == 0 || size > remaining - header)
                throw new UnreadableClipboardFormatException();
            var bytes = new byte[header + (int)size];
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                var target = pin.AddrOfPinnedObject();
                Marshal.WriteInt32(target, 0, picture.MappingMode);
                Marshal.WriteInt32(target, 4, picture.Width);
                Marshal.WriteInt32(target, 8, picture.Height);
                if (GetMetaFileBitsEx(picture.Handle, size, target + header) != size)
                    throw new UnreadableClipboardFormatException();
                return bytes;
            }
            finally
            {
                pin.Free();
            }
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private static byte[] ReadEnhMetafile(nint handle, int remaining)
    {
        var size = GetEnhMetaFileBits(handle, 0, null);
        if (size == 0 || size > remaining)
            throw new UnreadableClipboardFormatException();
        var bytes = new byte[size];
        if (GetEnhMetaFileBits(handle, size, bytes) != size)
            throw new UnreadableClipboardFormatException();
        return bytes;
    }

    private static byte[] ReadPalette(nint handle, int remaining)
    {
        var count = GetPaletteEntries(handle, 0, 0, 0);
        if (count is 0 or > ushort.MaxValue || remaining < 4 || count > (remaining - 4) / 4)
            throw new UnreadableClipboardFormatException();
        var bytes = new byte[4 + count * 4];
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var address = pin.AddrOfPinnedObject();
            Marshal.WriteInt16(address, 0, 0x300);
            Marshal.WriteInt16(address, 2, unchecked((short)count));
            if (GetPaletteEntries(handle, 0, count, address + 4) != count)
                throw new UnreadableClipboardFormatException();
            return bytes;
        }
        finally
        {
            pin.Free();
        }
    }

    internal static ClipboardStamp Write(nint owner, ClipboardStamp expected, IReadOnlyList<ClipboardEntry> entries, Func<bool> active)
    {
        var handles = new List<ClipboardHandle>(entries.Count);
        try
        {
            foreach (var entry in entries)
                handles.Add(Allocate(entry));

            using var opened = Open(owner);
            if (CurrentStamp() != expected)
                throw new ClipException(1, "Die Zwischenablage wurde inzwischen geändert.");
            var oldOwner = new nint(expected.Owner);
            if (oldOwner != 0 && oldOwner != owner &&
                SendMessageTimeout(oldOwner, 0, 0, 0, 0x0003, 500, out _) == 0)
                throw new ClipException(1, "Der Eigentümer der Windows-Zwischenablage antwortet nicht.");
            if (!active())
                throw new ClipException(1, "Der Auftrag für die Zwischenablage ist nicht mehr gültig.");
            if (CurrentStamp() != expected)
                throw new ClipException(1, "Die Zwischenablage wurde inzwischen geändert.");
            if (!EmptyClipboard())
                throw new ClipboardWriteException(null);
            foreach (var handle in handles)
            {
                if (SetClipboardData(handle.Format, handle.Value) == 0)
                    throw new ClipboardWriteException(opened.CloseWithStamp());
                handle.TransferOwnership();
            }
            return opened.CloseWithStamp();
        }
        finally
        {
            foreach (var handle in handles)
                handle.Dispose();
        }
    }

    private static ClipboardHandle Allocate(ClipboardEntry entry)
    {
        nint value;
        nint child = 0;
        switch (entry.Format)
        {
            case FormatBitmap:
            case FormatDisplayBitmap:
                value = AllocateBitmap(entry.Bytes);
                break;
            case FormatMetafile:
            case FormatDisplayMetafile:
                (value, child) = AllocateMetafile(entry.Bytes);
                break;
            case FormatEnhMetafile:
            case FormatDisplayEnhMetafile:
                value = SetEnhMetaFileBits((uint)entry.Bytes.Length, entry.Bytes);
                break;
            case FormatPalette:
                value = CreatePalette(entry.Bytes);
                break;
            default:
                value = AllocateMemory(entry.Bytes);
                break;
        }
        if (value == 0)
            throw new ClipboardWriteException(null);
        return new ClipboardHandle(entry.Format, value, child);
    }

    private static nint AllocateBitmap(byte[] bytes)
    {
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var address = pin.AddrOfPinnedObject();
            var bitmap = new Bitmap
            {
                Width = Marshal.ReadInt32(address, 0),
                Height = Marshal.ReadInt32(address, 4),
                BitsPixel = (ushort)Marshal.ReadInt32(address, 8),
                WidthBytes = Marshal.ReadInt32(address, 12),
                Planes = 1,
                Bits = address + 16,
            };
            var handle = CreateBitmapIndirect(in bitmap);
            if (handle != 0 && (GetObject(handle, Marshal.SizeOf<Bitmap>(), out var copy) == 0 ||
                copy.WidthBytes != bitmap.WidthBytes || copy.BitsPixel != bitmap.BitsPixel))
            {
                DeleteObject(handle);
                return 0;
            }
            return handle;
        }
        finally
        {
            pin.Free();
        }
    }

    private static (nint Value, nint Child) AllocateMetafile(byte[] bytes)
    {
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var address = pin.AddrOfPinnedObject();
            var child = SetMetaFileBitsEx((uint)(bytes.Length - 12), address + 12);
            if (child == 0)
                return (0, 0);
            var value = GlobalAlloc(MemoryMovable | ZeroInitialize, (nuint)Marshal.SizeOf<MetafilePict>());
            var target = value == 0 ? 0 : GlobalLock(value);
            if (target == 0)
            {
                DeleteMetaFile(child);
                if (value != 0)
                    GlobalFree(value);
                return (0, 0);
            }
            Marshal.StructureToPtr(new MetafilePict
            {
                MappingMode = Marshal.ReadInt32(address, 0),
                Width = Marshal.ReadInt32(address, 4),
                Height = Marshal.ReadInt32(address, 8),
                Handle = child,
            }, target, false);
            GlobalUnlock(value);
            return (value, child);
        }
        finally
        {
            pin.Free();
        }
    }

    private static nint AllocateMemory(byte[] bytes)
    {
        var handle = GlobalAlloc(MemoryMovable | ZeroInitialize, (nuint)bytes.Length);
        if (handle == 0 || bytes.Length == 0)
            return handle;
        var address = GlobalLock(handle);
        if (address == 0)
        {
            GlobalFree(handle);
            return 0;
        }
        Marshal.Copy(bytes, 0, address, bytes.Length);
        GlobalUnlock(handle);
        return handle;
    }

    internal static nint CreateOwnerWindow()
    {
        var window = CreateWindowEx(0, "STATIC", "md-clip", 0, 0, 0, 0, 0,
            new nint(-3), 0, 0, 0);
        if (window == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return window;
    }

    internal static void PumpOwnerWindow()
    {
        while (PeekMessage(out var message, 0, 0, 0, 1))
        {
            TranslateMessage(in message);
            DispatchMessage(in message);
        }
    }

    internal sealed class ClipboardScope : IDisposable
    {
        private bool _opened = true;

        internal ClipboardStamp CloseWithStamp()
        {
            var stamp = CurrentStamp();
            Dispose();
            // Beim Schließen kann Windows abgeleitete Textformate ergänzen. Das
            // Eigentümerfenster gehört nur uns und wird bei jedem Fremdschreiben ersetzt.
            var closed = CurrentStamp();
            return closed.Owner == stamp.Owner ? closed : stamp;
        }

        public void Dispose()
        {
            if (_opened)
            {
                CloseClipboard();
                _opened = false;
            }
        }
    }

    private sealed class ClipboardHandle(uint format, nint value, nint child) : IDisposable
    {
        internal uint Format { get; } = format;
        internal nint Value { get; private set; } = value;
        internal void TransferOwnership() => Value = 0;

        public void Dispose()
        {
            if (Value == 0)
                return;
            switch (Format)
            {
                case FormatBitmap:
                case FormatDisplayBitmap:
                case FormatPalette:
                    DeleteObject(Value);
                    break;
                case FormatEnhMetafile:
                case FormatDisplayEnhMetafile:
                    DeleteEnhMetaFile(Value);
                    break;
                default:
                    if (child != 0)
                        DeleteMetaFile(child);
                    GlobalFree(Value);
                    break;
            }
            Value = 0;
        }
    }

    private static uint RegisterFormat(string name)
    {
        var format = RegisterClipboardFormat(name);
        if (format == 0)
            throw new ClipException(1, "Ein benötigtes Windows-Zwischenablageformat ist nicht verfügbar.");
        return format;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        internal int Type, Width, Height, WidthBytes;
        internal ushort Planes, BitsPixel;
        internal nint Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MetafilePict
    {
        internal int MappingMode, Width, Height;
        internal nint Handle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DibSection
    {
        internal Bitmap Bitmap;
        internal uint Size;
        internal int Width, Height;
        internal ushort Planes, BitCount;
        internal uint Compression, SizeImage;
        internal int XPixelsPerMeter, YPixelsPerMeter;
        internal uint ColorsUsed, ColorsImportant, RedMask, GreenMask, BlueMask;
        internal nint Section;
        internal uint Offset;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        internal nint Window;
        internal uint Identifier;
        internal nuint WParam;
        internal nint LParam;
        internal uint Time;
        internal int X, Y;
        internal uint Private;
    }

    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint EnumClipboardFormats(uint previous);
    [DllImport("user32.dll", EntryPoint = "GetClipboardFormatNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClipboardFormatName(uint format, StringBuilder name, int maximum);
    [DllImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(uint extendedStyle, string className, string title,
        uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll")] internal static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static extern bool PeekMessage(out Message message, nint window, uint minimum, uint maximum, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(in Message message);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern nint DispatchMessage(in Message message);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern nint SendMessageTimeout(nint window, uint message, nuint wParam, nint lParam, uint flags, uint timeout, out nuint result);
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32.dll")] private static extern uint GlobalFlags(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint memory);
    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(nint handle, int bytes, out Bitmap bitmap);
    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static extern int GetBitmapObject(nint handle, int bytes, out DibSection bitmap);
    [DllImport("gdi32.dll")] private static extern int GetBitmapBits(nint bitmap, int bytes, nint output);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmapIndirect(in Bitmap bitmap);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("gdi32.dll")] private static extern uint GetMetaFileBitsEx(nint metafile, uint bytes, nint output);
    [DllImport("gdi32.dll")] private static extern nint SetMetaFileBitsEx(uint bytes, nint input);
    [DllImport("gdi32.dll")] private static extern bool DeleteMetaFile(nint metafile);
    [DllImport("gdi32.dll")] private static extern uint GetEnhMetaFileBits(nint metafile, uint bytes, [Out] byte[]? output);
    [DllImport("gdi32.dll")] private static extern nint SetEnhMetaFileBits(uint bytes, byte[] input);
    [DllImport("gdi32.dll")] private static extern bool DeleteEnhMetaFile(nint metafile);
    [DllImport("gdi32.dll")] private static extern uint GetPaletteEntries(nint palette, uint start, uint count, nint entries);
    [DllImport("gdi32.dll")] private static extern nint CreatePalette(byte[] logPalette);
}

internal sealed class UnreadableClipboardFormatException : Exception;
