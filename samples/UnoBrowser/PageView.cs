// SPDX-License-Identifier: Apache-2.0
using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using SkiaSharp;
using Starling.Common.Image;
using Uno.WinUI.Graphics2DSK;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace Starling.Samples.UnoBrowser;

/// <summary>Shows rendered page frames and reports pointer, scroll and key input in CSS pixels.</summary>
internal sealed partial class PageView : UserControl
{
    // CSS pixels per wheel notch, as desktop browsers scroll.
    private const double PixelsPerNotch = 100;
    private const double WheelDeltaPerNotch = 120;

    private static readonly SKSamplingOptions Linear = new(SKFilterMode.Linear, SKMipmapMode.None);

    private readonly Surface _surface = new() { IsHitTestVisible = false };

    public PageView()
    {
        // Pointer events did not reach a bare SKCanvasElement, so a transparent panel takes them.
        var panel = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        panel.Children.Add(_surface);
        Content = panel;
        IsTabStop = true;
        UseSystemFocusVisuals = false;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;

        Tapped += OnTapped;
        PointerMoved += OnPointerMoved;
        PointerWheelChanged += OnPointerWheelChanged;
        KeyDown += OnKeyDown;
        CharacterReceived += OnCharacterReceived;
    }

    public event EventHandler<PageInput>? Input;

    public void Present(RenderedBitmap frame) => _surface.Present(frame);

    private void OnTapped(object sender, TappedRoutedEventArgs e)
    {
        Focus(FocusState.Pointer);
        var p = e.GetPosition(this);
        Input?.Invoke(this, new PageInput.Click(p.X, p.Y));
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(this).Position;
        Input?.Invoke(this, new PageInput.Move(p.X, p.Y));
        e.Handled = true;
    }

    private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        var delta = point.Properties.MouseWheelDelta * PixelsPerNotch / WheelDeltaPerNotch;
        e.Handled = true;
        if (delta == 0)
        {
            return;
        }

        // A vertical delta is positive when the wheel moves away from the user, which scrolls content up.
        // A horizontal delta is positive when the wheel tilts right, which already matches the page's sign.
        var input = point.Properties.IsHorizontalMouseWheel
            ? new PageInput.Scroll(point.Position.X, point.Position.Y, delta, 0)
            : new PageInput.Scroll(point.Position.X, point.Position.Y, 0, -delta);
        Input?.Invoke(this, input);
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows))
        {
            return;
        }

        var named = e.Key switch
        {
            VirtualKey.Enter => "Enter",
            VirtualKey.Back => "Backspace",
            VirtualKey.Delete => "Delete",
            VirtualKey.Tab => "Tab",
            VirtualKey.Escape => "Escape",
            VirtualKey.Left => "ArrowLeft",
            VirtualKey.Right => "ArrowRight",
            VirtualKey.Up => "ArrowUp",
            VirtualKey.Down => "ArrowDown",
            VirtualKey.Home => "Home",
            VirtualKey.End => "End",
            VirtualKey.PageUp => "PageUp",
            VirtualKey.PageDown => "PageDown",
            _ => null,
        };
        if (named is null)
        {
            return;
        }

        Send(named);
        e.Handled = true;
    }

    // Printable keys arrive here so that shift and the keyboard layout have already produced the real character.
    private void OnCharacterReceived(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        if (char.IsControl(e.Character) || IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows))
        {
            return;
        }

        Send(e.Character.ToString());
        e.Handled = true;
    }

    private void Send(string key) =>
        Input?.Invoke(this, new PageInput.Key(key, IsDown(VirtualKey.Shift), IsDown(VirtualKey.Control), IsDown(VirtualKey.Menu)));

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private sealed partial class Surface : SKCanvasElement
    {
        private SKImage? _image;

        public void Present(RenderedBitmap frame)
        {
            ArgumentNullException.ThrowIfNull(frame);

            var previous = _image;
            _image = Wrap(frame);
            previous?.Dispose();
            Invalidate();
        }

        protected override void RenderOverride(SKCanvas canvas, Size area)
        {
            if (_image is not { } image)
            {
                return;
            }

            canvas.DrawImage(image, SKRect.Create((float)area.Width, (float)area.Height), Linear);
        }

        // The frame owns a fresh buffer that nothing else writes, so the image borrows it pinned instead of copying.
        // Skia may keep the image alive in a recorded picture after this control drops it; the release callback unpins then.
        private static SKImage Wrap(RenderedBitmap frame)
        {
            var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            var pin = GCHandle.Alloc(frame.Rgba, GCHandleType.Pinned);
            try
            {
                using var pixmap = new SKPixmap(info, pin.AddrOfPinnedObject(), info.RowBytes);
                return SKImage.FromPixels(pixmap, static (_, context) => ((GCHandle)context!).Free(), pin)
                    ?? throw new InvalidOperationException("Skia rejected the frame.");
            }
            catch
            {
                if (pin.IsAllocated)
                {
                    pin.Free();
                }

                throw;
            }
        }
    }
}
