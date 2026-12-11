using System.Diagnostics;
using System.Runtime.InteropServices;
using Deskswap.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct3D;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.Dxgi;
using Windows.Win32.Graphics.Dxgi.Common;

namespace Deskswap.CaptureBench;

/// <summary>An experiment: one monitor's picture through DXGI Desktop Duplication, read back to memory.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows8.0")]
internal sealed unsafe class Duplication : IDisposable
{
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly IDXGIOutputDuplication _duplication;
    private readonly ScreenRect _desktop;
    private ID3D11Texture2D? _staging;
    private ID3D11Texture2D? _latest;
    private ScreenRect _stagingArea;

    private Duplication(ID3D11Device device, ID3D11DeviceContext context, IDXGIOutputDuplication duplication, ScreenRect desktop)
    {
        _device = device;
        _context = context;
        _duplication = duplication;
        _desktop = desktop;
    }

    /// <summary>Gets how long making the device took, and making the duplication, in ms.</summary>
    public (double Device, double Duplicate) CreationMs { get; private set; }

    public static Duplication? Create(ScreenRect monitor)
    {
        long start = Stopwatch.GetTimestamp();
        var hr = PInvoke.CreateDXGIFactory1(out IDXGIFactory1 factory);
        if (hr.Failed)
        {
            return null;
        }

        for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Succeeded; a++)
        {
            for (uint o = 0; adapter.EnumOutputs(o, out var output).Succeeded; o++)
            {
                var desc = output.GetDesc();
                var rect = new ScreenRect(desc.DesktopCoordinates.left, desc.DesktopCoordinates.top, desc.DesktopCoordinates.right, desc.DesktopCoordinates.bottom);
                if (rect != monitor)
                {
                    continue;
                }

                hr = PInvoke.D3D11CreateDevice(
                    adapter, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_UNKNOWN, HMODULE.Null,
                    D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT, [], PInvoke.D3D11_SDK_VERSION,
                    out var device, out var context);
                if (hr.Failed)
                {
                    return null;
                }

                long deviceMade = Stopwatch.GetTimestamp();
                ((IDXGIOutput1)output).DuplicateOutput(device, out var duplication);
                return new Duplication(device, context, duplication, rect)
                {
                    CreationMs = (Stopwatch.GetElapsedTime(start, deviceMade).TotalMilliseconds, Stopwatch.GetElapsedTime(deviceMade).TotalMilliseconds),
                };
            }
        }

        return null;
    }

    /// <summary>
    /// Takes the newest frame if there is one (keeping a GPU copy of it), then reads the area back into memory from
    /// the newest frame seen. Returns false if no frame was ever seen.
    /// </summary>
    public string LastSplit { get; private set; } = string.Empty;

    /// <summary>
    /// Waits for the next update of the monitor's picture and returns when something was last drawn to it (a
    /// <see cref="Stopwatch"/> timestamp); 0 on a timeout or an update of the pointer only.
    /// </summary>
    public long NextPresent(uint timeoutMs)
    {
        try
        {
            _duplication.AcquireNextFrame(timeoutMs, out var info, out var resource);
            Marshal.ReleaseComObject(resource);
            _duplication.ReleaseFrame();
            return info.LastPresentTime;
        }
        catch (COMException ex) when (ex.HResult == unchecked((int)0x887A0027))
        {
            return 0; // DXGI_ERROR_WAIT_TIMEOUT: nothing new on screen.
        }
    }

    /// <summary>Gets when the frame <see cref="Capture"/> last got was presented (a <see cref="Stopwatch"/> timestamp), or 0.</summary>
    public long LastPresent { get; private set; }

    public bool Capture(ScreenRect area, uint* target, uint timeoutMs, out bool newFrame)
    {
        newFrame = false;
        long t0 = Stopwatch.GetTimestamp();
        try
        {
            _duplication.AcquireNextFrame(timeoutMs, out var info, out var resource);
            try
            {
                var texture = (ID3D11Texture2D)resource;
                if (_latest is null)
                {
                    texture.GetDesc(out var desc);
                    desc.Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT;
                    desc.BindFlags = 0;
                    desc.CPUAccessFlags = 0;
                    desc.MiscFlags = 0;
                    _device.CreateTexture2D(desc, null, out _latest);
                }

                _context.CopyResource(_latest, texture);
                newFrame = true;
                LastPresent = info.LastPresentTime;
                Marshal.ReleaseComObject(resource);
            }
            finally
            {
                _duplication.ReleaseFrame();
            }
        }
        catch (COMException ex) when (ex.HResult == unchecked((int)0x887A0027))
        {
            // DXGI_ERROR_WAIT_TIMEOUT: nothing new on screen since the last frame.
        }

        if (_latest is null)
        {
            return false;
        }

        if (_staging is null || _stagingArea.Width != area.Width || _stagingArea.Height != area.Height)
        {
            var desc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)area.Width,
                Height = (uint)area.Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
                Usage = D3D11_USAGE.D3D11_USAGE_STAGING,
                CPUAccessFlags = D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ,
            };
            _device.CreateTexture2D(desc, null, out _staging);
            _stagingArea = area;
        }

        long t1 = Stopwatch.GetTimestamp();
        var box = new D3D11_BOX
        {
            left = (uint)(area.Left - _desktop.Left),
            top = (uint)(area.Top - _desktop.Top),
            right = (uint)(area.Right - _desktop.Left),
            bottom = (uint)(area.Bottom - _desktop.Top),
            front = 0,
            back = 1,
        };
        _context.CopySubresourceRegion(_staging, 0, 0, 0, 0, _latest, 0, &box);
        _context.Map(_staging, 0, D3D11_MAP.D3D11_MAP_READ, 0, out var mapped);
        long t2 = Stopwatch.GetTimestamp();
        try
        {
            int rowBytes = area.Width * 4;
            for (int y = 0; y < area.Height; y++)
            {
                Buffer.MemoryCopy((byte*)mapped.pData + (y * mapped.RowPitch), (byte*)target + (y * rowBytes), rowBytes, rowBytes);
            }
        }
        finally
        {
            _context.Unmap(_staging, 0);
        }

        LastSplit = FormattableString.Invariant($"acquire+copy {Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds:0.0}, map {Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds:0.0}, memcpy {Stopwatch.GetElapsedTime(t2).TotalMilliseconds:0.0}");

        return true;
    }

    public void Dispose()
    {
        if (_staging is not null)
        {
            Marshal.ReleaseComObject(_staging);
        }

        if (_latest is not null)
        {
            Marshal.ReleaseComObject(_latest);
        }

        Marshal.ReleaseComObject(_duplication);
        Marshal.ReleaseComObject(_context);
        Marshal.ReleaseComObject(_device);
    }
}
