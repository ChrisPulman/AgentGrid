// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.Hardware.Camera2.Params;
using Android.Media;
using Android.OS;
using Android.Views;
using Android.Widget;
using ZXing;
using ZXing.Common;

namespace AgentGrid.Android;

/// <summary>Scans a QR code locally while an explicitly opened camera screen is visible.</summary>
[Activity(Label = "Scan AgentGrid pairing", Exported = false, ScreenOrientation = ScreenOrientation.Portrait)]
[SupportedOSPlatform("android28.0")]
[System.Diagnostics.DebuggerDisplay("QR scan complete: {_finished}")]
public sealed class QrScannerActivity : Activity, TextureView.ISurfaceTextureListener, ImageReader.IOnImageAvailableListener
{
    /// <summary>Identifies the user-initiated camera request.</summary>
    private const int CameraPermissionRequest = 71;

    /// <summary>Provides an actionable local camera diagnostic.</summary>
    private const string PreviewFailure = "The camera preview failed. Paste the pairing payload instead.";

    /// <summary>Bounds preview processing cost.</summary>
    private const int MaximumFrameDimension = 1280;

    /// <summary>Bounds queued camera images.</summary>
    private const int MaximumImages = 2;

    /// <summary>Throttles QR decoding.</summary>
    private const int FrameInterval = 200;

    /// <summary>Completes the single active scan.</summary>
    private static TaskCompletionSource<string?>? _pending;

    /// <summary>Decodes only QR payloads on the camera worker.</summary>
    private readonly BarcodeReaderGeneric _decoder = new() { AutoRotate = true, Options = new DecodingOptions { PossibleFormats = [BarcodeFormat.QR_CODE], TryHarder = true } };

    /// <summary>Displays the live camera surface.</summary>
    private TextureView? _preview;

    /// <summary>Owns the currently opened camera.</summary>
    private CameraDevice? _camera;

    /// <summary>Owns repeating preview capture.</summary>
    private CameraCaptureSession? _capture;

    /// <summary>Receives temporary luminance frames.</summary>
    private ImageReader? _images;

    /// <summary>Connects preview to the camera.</summary>
    private Surface? _surface;

    /// <summary>Processes frames outside the UI thread.</summary>
    private HandlerThread? _worker;

    /// <summary>Schedules camera frame callbacks.</summary>
    private Handler? _handler;

    /// <summary>Prevents completion after cancellation.</summary>
    private int _finished;

    /// <summary>Prevents overlapping camera opens.</summary>
    private bool _opening;

    /// <summary>Limits decoding to five frames per second.</summary>
    private long _lastFrame;

    /// <summary>Opens one cancellable scan without retaining the calling activity.</summary>
    /// <param name="host">The foreground application host.</param>
    /// <returns>QR text, or null when cancelled.</returns>
    public static Task<string?> ScanAsync(Activity host)
    {
        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _pending, completion, null) is not null)
        {
            return Task.FromResult<string?>(null);
        }

        host.RunOnUiThread(() =>
        {
            try
            {
                host.StartActivity(new Intent(host, typeof(QrScannerActivity)));
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Interlocked.Exchange(ref _pending, null)?.TrySetException(new InvalidOperationException("The camera could not be opened. Paste the pairing payload instead."));
            }
        });
        return completion.Task;
    }

    /// <inheritdoc />
    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != CameraPermissionRequest)
        {
            return;
        }

        if (grantResults.Length == 0 || grantResults[0] != Permission.Granted)
        {
            Fail("Camera permission was denied. Paste the pairing payload instead.");
            return;
        }

        OpenCamera();
    }

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnSurfaceTextureAvailable(SurfaceTexture surface, int width, int height) => OpenCamera();

    /// <inheritdoc />
    public bool OnSurfaceTextureDestroyed(SurfaceTexture surface)
    {
        CloseCamera();
        return true;
    }

    /// <inheritdoc />
    public void OnSurfaceTextureSizeChanged(SurfaceTexture surface, int width, int height) { }

    /// <inheritdoc />
    public void OnSurfaceTextureUpdated(SurfaceTexture surface) { }

    /// <inheritdoc />
    public void OnImageAvailable(ImageReader? reader)
    {
        try
        {
            using var frame = reader?.AcquireLatestImage();
            try
            {
                if (frame is null || Volatile.Read(ref _finished) != 0 || System.Environment.TickCount64 - _lastFrame < FrameInterval)
                {
                    return;
                }

                _lastFrame = System.Environment.TickCount64;
                ReadFrame(frame);
            }
            finally
            {
                // Dispose releases the JNI reference. Close returns the camera buffer to ImageReader.
                frame?.Close();
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            RunOnUiThread(() => Fail(PreviewFailure));
        }
    }

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.AddFlags(WindowManagerFlags.Secure);
        var layout = new LinearLayout(this) { Orientation = global::Android.Widget.Orientation.Vertical };
        layout.AddView(new TextView(this) { Text = "Point the camera at the Master's pairing QR code. Images are processed on this phone and never saved or uploaded." });
        _preview = new(this) { SurfaceTextureListener = this };
        layout.AddView(_preview, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        var cancel = new Button(this) { Text = "Cancel" };
        cancel.Click += (_, _) => Complete(null);
        layout.AddView(cancel);
        SetContentView(layout);
        if (CheckSelfPermission(global::Android.Manifest.Permission.Camera) != Permission.Granted)
        {
            RequestPermissions([global::Android.Manifest.Permission.Camera], CameraPermissionRequest);
        }
    }

    /// <inheritdoc />
    protected override void OnResume()
    {
        base.OnResume();
        OpenCamera();
    }

    /// <inheritdoc />
    protected override void OnPause()
    {
        CloseCamera();
        base.OnPause();
    }

    /// <inheritdoc />
    protected override void OnDestroy()
    {
        CloseCamera();
        if (Volatile.Read(ref _finished) == 0)
        {
            Interlocked.Exchange(ref _pending, null)?.TrySetResult(null);
        }

        base.OnDestroy();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CloseCamera();
            _preview?.Dispose();
            _images?.Dispose();
            _surface?.Dispose();
            _handler?.Dispose();
            _worker?.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Finds the rear camera without requiring camera hardware.</summary>
    /// <param name="manager">The native camera manager.</param>
    /// <returns>The selected rear camera identifier.</returns>
    /// <exception cref="InvalidOperationException">No rear camera is available.</exception>
    private static string FindRearCamera(CameraManager manager)
    {
        foreach (var candidate in manager.GetCameraIdList())
        {
            using var characteristics = manager.GetCameraCharacteristics(candidate);
            if ((characteristics.Get(CameraCharacteristics.LensFacing) as Java.Lang.Integer)?.IntValue() != (int)LensFacing.Back)
            {
                continue;
            }

            return candidate;
        }

        throw new InvalidOperationException();
    }

    /// <summary>Chooses a bounded supported luminance frame.</summary>
    /// <param name="manager">The native camera manager.</param>
    /// <param name="id">The selected rear camera.</param>
    /// <returns>The selected frame dimensions.</returns>
    /// <exception cref="InvalidOperationException">No compatible frame size exists.</exception>
    private static global::Android.Util.Size FindFrameSize(CameraManager manager, string id)
    {
        using var characteristics = manager.GetCameraCharacteristics(id);
        var map = (StreamConfigurationMap?)characteristics.Get(CameraCharacteristics.ScalerStreamConfigurationMap);
        global::Android.Util.Size? size = null;
        foreach (var candidate in map?.GetOutputSizes((int)ImageFormatType.Yuv420888) ?? [])
        {
            if (candidate.Width <= MaximumFrameDimension && candidate.Height <= MaximumFrameDimension
                && (size is null || candidate.Width * candidate.Height > size.Width * size.Height))
            {
                size = candidate;
            }
        }

        return size ?? throw new InvalidOperationException();
    }

    /// <summary>Copies a strided camera frame for local decoding.</summary>
    /// <param name="frame">The acquired temporary image.</param>
    private void ReadFrame(Image frame)
    {
        var plane = frame.GetPlanes()?[0];
        var buffer = plane?.Buffer;
        if (plane is null || buffer is null)
        {
            return;
        }

        // YUV_420_888 has a contiguous luminance plane with optional row padding.
        // Cross the Java boundary once per frame, even on padded camera buffers.
        var width = frame.Width;
        var height = frame.Height;
        var stride = plane.RowStride;
        var bytes = new byte[((height - 1) * stride) + width];
        _ = buffer.Get(bytes);
        if (stride != width)
        {
            for (var y = 1; y < height; y++)
            {
                System.Buffer.BlockCopy(bytes, y * stride, bytes, y * width, width);
            }
        }

        DecodeFrame(frame, bytes);
    }

    /// <summary>Decodes temporary luminance bytes on the camera worker.</summary>
    /// <param name="frame">The frame dimensions.</param>
    /// <param name="bytes">The contiguous luminance buffer.</param>
    private void DecodeFrame(Image frame, byte[] bytes)
    {
        var source = new PlanarYUVLuminanceSource(bytes, frame.Width, frame.Height, 0, 0, frame.Width, frame.Height, false);
        var result = _decoder.Decode(source);
        if (!string.IsNullOrWhiteSpace(result?.Text))
        {
            RunOnUiThread(() => Complete(result.Text));
        }
    }

    /// <summary>Opens a rear camera after permission and preview readiness.</summary>
    /// <exception cref="InvalidOperationException">Camera services are unavailable.</exception>
    private void OpenCamera()
    {
        if (Volatile.Read(ref _finished) != 0 || _opening || _camera is not null || _preview?.IsAvailable != true
            || CheckSelfPermission(global::Android.Manifest.Permission.Camera) != Permission.Granted)
        {
            return;
        }

        try
        {
            var manager = (CameraManager?)GetSystemService(CameraService) ?? throw new InvalidOperationException();
            var id = FindRearCamera(manager);
            var size = FindFrameSize(manager, id);

            _worker = new("AgentGridQr");
            _worker.Start();
            _handler = new(_worker.Looper!);
            _images = ImageReader.NewInstance(size.Width, size.Height, ImageFormatType.Yuv420888, MaximumImages);
            _images.SetOnImageAvailableListener(this, _handler);
            _preview.SurfaceTexture!.SetDefaultBufferSize(size.Width, size.Height);
            _surface = new(_preview.SurfaceTexture);
            _opening = true;
            manager.OpenCamera(id, new CameraState(this), null);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Fail("The camera is unavailable. Paste the pairing payload instead.");
        }
    }

    /// <summary>Attaches preview and decoder outputs to the open device.</summary>
    /// <param name="camera">The newly opened camera.</param>
    private void CameraOpened(CameraDevice camera)
    {
        _opening = false;
        if (Volatile.Read(ref _finished) != 0 || _images is null || _surface is null)
        {
            camera.Close();
            return;
        }

        _camera = camera;
        try
        {
            var outputs = new List<OutputConfiguration> { new(_surface), new(_images.Surface!) };
            camera.CreateCaptureSession(new((int)SessionType.Regular, outputs, MainExecutor!, new CaptureState(this)));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Fail(PreviewFailure);
        }
    }

    /// <summary>Starts continuous autofocus and preview capture.</summary>
    /// <param name="session">The configured capture session.</param>
    private void StartPreview(CameraCaptureSession session)
    {
        if (_camera is null || _surface is null || _images is null || Volatile.Read(ref _finished) != 0)
        {
            session.Close();
            return;
        }

        try
        {
            _capture = session;
            using var request = _camera.CreateCaptureRequest(CameraTemplate.Preview);
            request.AddTarget(_surface);
            request.AddTarget(_images.Surface!);
            request.Set(CaptureRequest.ControlAfMode!, (int)ControlAFMode.ContinuousPicture);
            _ = session.SetRepeatingRequest(request.Build(), null, null);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Fail(PreviewFailure);
        }
    }

    /// <summary>Stops capture before releasing frame and worker resources.</summary>
    private void CloseCamera()
    {
        _capture?.Close();
        _capture?.Dispose();
        _capture = null;
        _camera?.Close();
        _camera?.Dispose();
        _camera = null;
        CloseWorker();
        _images?.Close();
        _images?.Dispose();
        _images = null;
        _surface?.Dispose();
        _surface = null;
    }

    /// <summary>Drains callbacks before frame resources are released.</summary>
    private void CloseWorker()
    {
        _worker?.QuitSafely();
        _worker?.Join();
        _handler?.Dispose();
        _handler = null;
        _worker?.Dispose();
        _worker = null;
    }

    /// <summary>Returns a decoded payload or cancellation once.</summary>
    /// <param name="text">The scanned QR text, or null.</param>
    private void Complete(string? text)
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0)
        {
            return;
        }

        Interlocked.Exchange(ref _pending, null)?.TrySetResult(text);
        Finish();
    }

    /// <summary>Returns an actionable camera error without payload details.</summary>
    /// <param name="message">A safe, local diagnostic.</param>
    private void Fail(string message)
    {
        _ = Interlocked.Exchange(ref _finished, 1);
        Interlocked.Exchange(ref _pending, null)?.TrySetException(new InvalidOperationException(message));
        Finish();
    }

    /// <summary>Adapts native device callbacks to the scan lifetime.</summary>
    /// <param name="owner">The scan screen.</param>
    private sealed class CameraState(QrScannerActivity owner) : CameraDevice.StateCallback
    {
        /// <inheritdoc />
        public override void OnOpened(CameraDevice camera) => owner.CameraOpened(camera);

        /// <inheritdoc />
        public override void OnDisconnected(CameraDevice camera)
        {
            camera.Close();
            owner.Complete(null);
        }

        /// <inheritdoc />
        public override void OnError(CameraDevice camera, CameraError error)
        {
            camera.Close();
            owner.Fail("The camera is unavailable. Paste the pairing payload instead.");
        }
    }

    /// <summary>Adapts native preview configuration callbacks.</summary>
    /// <param name="owner">The scan screen.</param>
    private sealed class CaptureState(QrScannerActivity owner) : CameraCaptureSession.StateCallback
    {
        /// <inheritdoc />
        public override void OnConfigured(CameraCaptureSession session) => owner.StartPreview(session);

        /// <inheritdoc />
        public override void OnConfigureFailed(CameraCaptureSession session) => owner.Fail(PreviewFailure);
    }
}
