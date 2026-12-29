// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AVFoundation;
using CoreFoundation;
using Foundation;
using UIKit;

namespace AgentGrid.iOS;

/// <summary>Reads QR metadata locally without recording camera images.</summary>
[DebuggerDisplay("Native QR scanner")]
internal sealed class QrScanner : UIViewController
{
    /// <summary>The horizontal cancel button inset.</summary>
    private const int CancelInset = 20;

    /// <summary>The top cancel button inset.</summary>
    private const int CancelTop = 12;

    /// <summary>The accessible button height.</summary>
    private const int CancelHeight = 48;

    /// <summary>The cancel button width.</summary>
    private const int CancelWidth = 150;

    /// <summary>Completes after capture stops and the scanner closes.</summary>
    private readonly TaskCompletionSource<string?> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The local metadata capture session.</summary>
    private readonly AVCaptureSession _session = new();

    /// <summary>Serializes camera configuration, starting, and stopping.</summary>
    private readonly DispatchQueue _captureQueue = new("com.chrispulman.agentgrid.qr");

    /// <summary>Retains the metadata callback.</summary>
    private MetadataDelegate? _metadata;

    /// <summary>The camera input.</summary>
    private AVCaptureDeviceInput? _input;

    /// <summary>The QR metadata output.</summary>
    private AVCaptureMetadataOutput? _output;

    /// <summary>The local camera preview.</summary>
    private AVCaptureVideoPreviewLayer? _preview;

    /// <summary>Cancels capture when the application enters the background.</summary>
    private NSObject? _backgroundObserver;

    /// <summary>Ensures a single terminal result.</summary>
    private int _finished;

    /// <inheritdoc />
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        var view = View ?? throw new InvalidOperationException("The scanner view is unavailable.");
        view.BackgroundColor = UIColor.Black;
        var cancel = UIButton.FromType(UIButtonType.System);
        cancel.SetTitle("Cancel scan", UIControlState.Normal);
        cancel.AccessibilityLabel = "Cancel QR code scan";
        cancel.BackgroundColor = UIColor.SystemBackground;
        cancel.TranslatesAutoresizingMaskIntoConstraints = false;
        cancel.TouchUpInside += (_, _) => Finish(null);
        view.AddSubview(cancel);
        NSLayoutConstraint.ActivateConstraints([
            cancel.LeadingAnchor.ConstraintEqualTo(view.SafeAreaLayoutGuide.LeadingAnchor, CancelInset),
            cancel.TopAnchor.ConstraintEqualTo(view.SafeAreaLayoutGuide.TopAnchor, CancelTop),
            cancel.HeightAnchor.ConstraintEqualTo(CancelHeight),
            cancel.WidthAnchor.ConstraintEqualTo(CancelWidth),
        ]);
        _metadata = new(this);
        _backgroundObserver = UIApplication.Notifications.ObserveDidEnterBackground((_, _) => Finish(null));
    }

    /// <inheritdoc />
    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        _captureQueue.DispatchAsync(() =>
        {
            try
            {
                if (Volatile.Read(ref _finished) != 0)
                {
                    return;
                }

                using var camera = AVCaptureDevice.GetDefaultDevice(AVMediaTypes.Video)
                    ?? throw new InvalidOperationException("This device does not have an available camera.");
                _input = AVCaptureDeviceInput.FromDevice(camera, out var error);
                using (error)
                {
                    if (_input is null || !_session.CanAddInput(_input))
                    {
                        throw new InvalidOperationException("The camera is unavailable. Close other camera apps and try again.");
                    }
                }

                _session.AddInput(_input);
                _output = new();
                if (!_session.CanAddOutput(_output))
                {
                    throw new InvalidOperationException("QR scanning is unavailable on this device.");
                }

                _session.AddOutput(_output);
                _output.SetDelegate(_metadata, DispatchQueue.MainQueue);
                _output.MetadataObjectTypes = AVMetadataObjectType.QRCode;
                BeginInvokeOnMainThread(() =>
                {
                    if (Volatile.Read(ref _finished) == 0 && View is { } view)
                    {
                        _preview = new(_session) { Frame = view.Bounds, VideoGravity = AVLayerVideoGravity.ResizeAspectFill };
                        view.Layer.InsertSublayer(_preview, 0);
                    }
                });
                _session.StartRunning();
            }
            catch (Exception error)
            {
                BeginInvokeOnMainThread(() => Finish(null, error));
            }
        });
    }

    /// <inheritdoc />
    public override void ViewDidLayoutSubviews()
    {
        base.ViewDidLayoutSubviews();
        if (_preview is not null && View is { } view)
        {
            _preview.Frame = view.Bounds;
        }
    }

    /// <inheritdoc />
    public override void ViewDidDisappear(bool animated)
    {
        base.ViewDidDisappear(animated);
        Finish(null);
    }

    /// <summary>Requests camera permission and presents a cancellable scanner.</summary>
    /// <returns>The decoded text, or null when cancelled.</returns>
    /// <exception cref="InvalidOperationException">Camera permission or a foreground window is unavailable.</exception>
    internal static async Task<string?> ScanAsync()
    {
        if (!await AVCaptureDevice.RequestAccessForMediaTypeAsync(AVAuthorizationMediaType.Video).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Allow AgentGrid camera access in iOS Settings to scan a pairing QR code.");
        }

        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            try
            {
                var presenter = FindPresenter();

                while (presenter?.PresentedViewController is { } presented)
                {
                    presenter = presented;
                }

                if (presenter is null)
                {
                    throw new InvalidOperationException("The camera scanner is unavailable while AgentGrid is inactive.");
                }

                var scanner = new QrScanner { ModalPresentationStyle = UIModalPresentationStyle.FullScreen };
                presenter.PresentViewController(scanner, true, null);
                _ = scanner.CompleteAsync(completion);
            }
            catch (Exception error)
            {
                _ = completion.TrySetException(error);
            }
        });
        return await completion.Task.ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _backgroundObserver?.Dispose();
            _preview?.RemoveFromSuperLayer();
            _preview?.Dispose();
            _output?.Dispose();
            _input?.Dispose();
            _metadata?.Dispose();
            _session.Dispose();
            _captureQueue.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Finds the active native window without using an inactive scene.</summary>
    /// <returns>The active window controller.</returns>
    private static UIViewController? FindPresenter()
    {
        foreach (var scene in UIApplication.SharedApplication.ConnectedScenes)
        {
            if (scene is UIWindowScene { ActivationState: UISceneActivationState.ForegroundActive } windowScene)
            {
                foreach (var window in windowScene.Windows)
                {
                    if (window.IsKeyWindow)
                    {
                        return window.RootViewController;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>Completes the outer request and disposes the dismissed scanner.</summary>
    /// <param name="completion">The caller completion.</param>
    /// <returns>The completion operation.</returns>
    private async Task CompleteAsync(TaskCompletionSource<string?> completion)
    {
        try
        {
            _ = completion.TrySetResult(await _completion.Task.ConfigureAwait(false));
        }
        catch (Exception error)
        {
            _ = completion.TrySetException(error);
        }
        finally
        {
            BeginInvokeOnMainThread(Dispose);
        }
    }

    /// <summary>Stops capture before dismissing and completing exactly once.</summary>
    /// <param name="value">The QR text or null for cancellation.</param>
    /// <param name="error">An actionable camera failure.</param>
    private void Finish(string? value, Exception? error = null)
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0)
        {
            return;
        }

        _backgroundObserver?.Dispose();
        _backgroundObserver = null;
        _captureQueue.DispatchAsync(() =>
        {
            _session.StopRunning();
            BeginInvokeOnMainThread(() =>
            {
                DismissViewController(true, () =>
                {
                    if (error is null)
                    {
                        _ = _completion.TrySetResult(value);
                    }
                    else
                    {
                        _ = _completion.TrySetException(error);
                    }
                });
            });
        });
    }

    /// <summary>Passes only QR text to the pairing flow.</summary>
    /// <param name="scanner">The scanner receiving decoded QR text.</param>
    [DebuggerDisplay("QR metadata callback")]
    private sealed class MetadataDelegate(QrScanner scanner) : AVCaptureMetadataOutputObjectsDelegate
    {
        /// <inheritdoc />
        public override void DidOutputMetadataObjects(AVCaptureMetadataOutput captureOutput, AVMetadataObject[] metadataObjects, AVCaptureConnection connection)
        {
            foreach (var metadata in metadataObjects)
            {
                if (metadata is not AVMetadataMachineReadableCodeObject { StringValue: { Length: > 0 } value })
                {
                    continue;
                }

                scanner.Finish(value);
                return;
            }
        }
    }
}
