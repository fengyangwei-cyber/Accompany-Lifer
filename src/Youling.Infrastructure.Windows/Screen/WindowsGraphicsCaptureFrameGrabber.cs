using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using WinRT;

namespace Youling.Infrastructure.Windows.Screen;

/// <summary>
/// 单次、有界的 Windows Graphics Capture 抓帧。每次调用建立独立 D3D 设备和 frame pool，
/// 只保留一个 frame，复制到 staging texture 并读回，然后立即释放 GPU/WinRT 资源。
/// 调用方必须先完成 B2 的窗口策略与 UIA 阻断判断。
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public static class WindowsGraphicsCaptureFrameGrabber
{
    private static readonly Guid GraphicsCaptureItemGuid =
        new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid Texture2DGuid =
        new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");

    public static async ValueTask<WindowsGraphicsCaptureResult> CaptureAsync(
        nint windowHandle,
        WindowsGraphicsCaptureLimits? limits = null,
        TimeSpan? frameTimeout = null,
        CancellationToken cancellationToken = default)
    {
        var selectedLimits = limits ?? new WindowsGraphicsCaptureLimits();
        var timeout = frameTimeout ?? TimeSpan.FromSeconds(2);
        if (windowHandle == 0
            || !selectedLimits.IsValid
            || timeout <= TimeSpan.Zero
            || timeout > TimeSpan.FromSeconds(10))
        {
            return Failed(
                WindowsGraphicsCaptureStatus.Failed,
                "invalid_request");
        }

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)
            || !GraphicsCaptureSession.IsSupported())
        {
            return Failed(
                WindowsGraphicsCaptureStatus.Unsupported,
                "graphics_capture_unsupported");
        }

        GraphicsCaptureItem? item = null;
        Direct3D11CaptureFramePool? framePool = null;
        GraphicsCaptureSession? session = null;
        Direct3D11CaptureFrame? capturedFrame = null;
        ID3D11Device? device = null;
        ID3D11DeviceContext? context = null;
        IDXGIDevice? dxgiDevice = null;
        IDirect3DDevice? direct3DDevice = null;
        using var timeoutCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCancellation.CancelAfter(timeout);
        try
        {
            item = CreateItemForWindow(windowHandle);
            var itemSize = item.Size;
            if (itemSize.Width <= 0
                || itemSize.Height <= 0
                || itemSize.Width > selectedLimits.MaximumDimension
                || itemSize.Height > selectedLimits.MaximumDimension
                || (long)itemSize.Width * itemSize.Height * 4
                > selectedLimits.MaximumFrameBytes)
            {
                return Failed(
                    WindowsGraphicsCaptureStatus.FrameTooLarge,
                    "frame_size_limit");
            }

            CreateDevice(out device, out context);
            dxgiDevice = device.QueryInterface<IDXGIDevice>();
            direct3DDevice = CreateDirect3DDevice(dxgiDevice);
            framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                direct3DDevice,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                selectedLimits.FramePoolBufferCount,
                itemSize);
            var firstFrame = new TaskCompletionSource<Direct3D11CaptureFrame>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            framePool.FrameArrived += (pool, _) =>
            {
                var frame = pool.TryGetNextFrame();
                if (frame is null
                    || !firstFrame.TrySetResult(frame))
                {
                    frame?.Dispose();
                }
            };
            session = framePool.CreateCaptureSession(item);
            session.StartCapture();
            capturedFrame = await firstFrame.Task
                .WaitAsync(timeoutCancellation.Token)
                .ConfigureAwait(false);

            var readback = ReadFrame(
                capturedFrame,
                device,
                context,
                selectedLimits);
            return readback;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return Failed(
                WindowsGraphicsCaptureStatus.TimedOut,
                "frame_timeout");
        }
        catch (UnauthorizedAccessException)
        {
            return Failed(
                WindowsGraphicsCaptureStatus.AccessDenied,
                "capture_access_denied");
        }
        catch (COMException exception) when (exception.HResult is unchecked((int)0x80070005))
        {
            return Failed(
                WindowsGraphicsCaptureStatus.AccessDenied,
                "capture_access_denied");
        }
        catch (COMException exception) when (exception.HResult is
                     unchecked((int)0x887A0005)
                     or unchecked((int)0x887A0006)
                     or unchecked((int)0x887A0007))
        {
            return Failed(
                WindowsGraphicsCaptureStatus.DeviceLost,
                "graphics_device_lost");
        }
        catch
        {
            return Failed(
                WindowsGraphicsCaptureStatus.Failed,
                "capture_failed");
        }
        finally
        {
            capturedFrame?.Dispose();
            session?.Dispose();
            framePool?.Dispose();
            direct3DDevice?.Dispose();
            dxgiDevice?.Dispose();
            context?.Dispose();
            device?.Dispose();
        }
    }

    private static WindowsGraphicsCaptureResult ReadFrame(
        Direct3D11CaptureFrame frame,
        ID3D11Device device,
        ID3D11DeviceContext context,
        WindowsGraphicsCaptureLimits limits)
    {
        using var texture = GetTexture(frame.Surface);
        var description = texture.Description;
        var width = checked((int)description.Width);
        var height = checked((int)description.Height);
        var rowPitch = checked(width * 4);
        var totalBytes = checked((long)rowPitch * height);
        if (width <= 0
            || height <= 0
            || width > limits.MaximumDimension
            || height > limits.MaximumDimension
            || totalBytes > limits.MaximumFrameBytes)
        {
            return Failed(
                WindowsGraphicsCaptureStatus.FrameTooLarge,
                "frame_size_limit");
        }

        var stagingDescription = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = description.Format,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read,
            MiscFlags = ResourceOptionFlags.None
        };
        using var staging = device.CreateTexture2D(stagingDescription);
        context.CopyResource(staging, texture);
        var mapped = context.Map(
            staging,
            0,
            MapMode.Read,
            Vortice.Direct3D11.MapFlags.None);
        var padding = checked((int)mapped.RowPitch - rowPitch);
        if (padding < 0)
        {
            context.Unmap(staging, 0);
            return Failed(WindowsGraphicsCaptureStatus.Failed, "invalid_row_pitch");
        }

        var pixels = ArrayPool<byte>.Shared.Rent(checked((int)totalBytes));
        try
        {
            for (var row = 0; row < height; row++)
            {
                Marshal.Copy(
                    nint.Add(
                        mapped.DataPointer,
                        checked(row * (int)mapped.RowPitch)),
                    pixels,
                    row * rowPitch,
                    rowPitch);
            }

            if (IsUniformBlack(pixels.AsSpan(0, checked((int)totalBytes))))
            {
                Array.Clear(pixels);
                ArrayPool<byte>.Shared.Return(pixels);
                return Failed(
                    WindowsGraphicsCaptureStatus.ProtectedOrBlack,
                    "protected_or_black_frame");
            }

            return new(
                WindowsGraphicsCaptureStatus.Captured,
                new CapturedScreenFrame(
                    pixels,
                    width,
                    height,
                    rowPitch,
                    DateTimeOffset.UtcNow),
                ErrorCode: null);
        }
        catch
        {
            Array.Clear(pixels);
            ArrayPool<byte>.Shared.Return(pixels);
            throw;
        }
        finally
        {
            context.Unmap(staging, 0);
        }
    }

    private static ID3D11Texture2D GetTexture(IDirect3DSurface surface)
    {
        var access = surface.As<IDirect3DDxgiInterfaceAccess>();
        var textureGuid = Texture2DGuid;
        var result = access.GetInterface(ref textureGuid, out var texturePointer);
        Marshal.ThrowExceptionForHR(result);
        if (texturePointer == 0)
        {
            throw new COMException("Captured surface did not expose a D3D11 texture.");
        }

        return new ID3D11Texture2D(texturePointer);
    }

    private static GraphicsCaptureItem CreateItemForWindow(nint windowHandle)
    {
        var interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        var itemGuid = GraphicsCaptureItemGuid;
        var result = interop.CreateForWindow(
            windowHandle,
            ref itemGuid,
            out var itemPointer);
        Marshal.ThrowExceptionForHR(result);
        try
        {
            return GraphicsCaptureItem.FromAbi(itemPointer);
        }
        finally
        {
            Marshal.Release(itemPointer);
        }
    }

    private static void CreateDevice(
        out ID3D11Device device,
        out ID3D11DeviceContext context)
    {
        var featureLevels = new[]
        {
            FeatureLevel.Level_11_1,
            FeatureLevel.Level_11_0
        };
        var result = D3D11.D3D11CreateDevice(
            null,
            DriverType.Hardware,
            DeviceCreationFlags.BgraSupport,
            featureLevels,
            out device,
            out context);
        result.CheckError();
    }

    private static IDirect3DDevice CreateDirect3DDevice(IDXGIDevice dxgiDevice)
    {
        var result = CreateDirect3D11DeviceFromDXGIDevice(
            dxgiDevice.NativePointer,
            out var direct3DDevicePointer);
        Marshal.ThrowExceptionForHR(result);
        try
        {
            return MarshalInterface<IDirect3DDevice>
                .FromAbi(direct3DDevicePointer);
        }
        finally
        {
            Marshal.Release(direct3DDevicePointer);
        }
    }

    private static bool IsUniformBlack(ReadOnlySpan<byte> pixels)
    {
        // 对受保护/纯黑画面做快速拒绝；不把像素保存或传给调用方。
        for (var index = 0; index < pixels.Length; index++)
        {
            if (pixels[index] != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static WindowsGraphicsCaptureResult Failed(
        WindowsGraphicsCaptureStatus status,
        string errorCode) =>
        new(status, Frame: null, errorCode);

    [ComImport]
    [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        [PreserveSig]
        int CreateForWindow(
            nint window,
            ref Guid interfaceId,
            out nint result);
    }

    [ComImport]
    [Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        [PreserveSig]
        int GetInterface(
            ref Guid interfaceId,
            out nint result);
    }

    [DllImport("d3d11.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(
        nint dxgiDevice,
        out nint graphicsDevice);
}
