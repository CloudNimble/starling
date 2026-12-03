// SPDX-License-Identifier: Apache-2.0
using Microsoft.Maui.Controls.Shapes;

namespace Starling.Samples.MauiBrowser;

/// <summary>
/// The URL well. At rest it shows the address in segments: faint scheme, full host, muted path.
/// Clicking it swaps in an editor.
/// </summary>
internal sealed class AddressBar : Border
{
    private readonly Border _well;
    private readonly Label _display;
    private readonly ContentView _security;
    private bool _hovered;
    private string _url = "";

    public Entry Editor { get; }

    /// <summary>Raised with the trimmed editor text when the user presses Return.</summary>
    public event EventHandler<string>? Submitted;

    public AddressBar()
    {
        _display = new Label
        {
            FontFamily = Theme.Mono,
            FontSize = 13,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(4, 0, 0, 0),
            InputTransparent = true,
        };

        Editor = new Entry
        {
            FontFamily = Theme.Mono,
            FontSize = 13,
            TextColor = Theme.Text,
            BackgroundColor = Colors.Transparent,
            VerticalOptions = LayoutOptions.Center,
            IsSpellCheckEnabled = false,
            IsTextPredictionEnabled = false,
            Keyboard = Keyboard.Url,
            ReturnType = ReturnType.Go,
            IsVisible = false,
        };
        SemanticProperties.SetDescription(Editor, "Address");
        Editor.Completed += (_, _) =>
        {
            var text = Editor.Text?.Trim() ?? "";
            if (text.Length > 0)
            {
                Submitted?.Invoke(this, text);
            }
        };
        Editor.Focused += (_, _) => Paint();
        Editor.Unfocused += (_, _) =>
        {
            Editor.IsVisible = _url.Length == 0;
            _display.IsVisible = !Editor.IsVisible;
            Paint();
        };

        _security = new ContentView { WidthRequest = 38, InputTransparent = true };

        var content = new Grid { Margin = new Thickness(0, 0, 10, 0) };
        content.Add(_display);
        content.Add(Editor);

        var row = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
        };
        row.Add(_security, 0);
        row.Add(content, 1);

        _well = new Border
        {
            Content = row,
            HeightRequest = 38,
            BackgroundColor = Theme.Surface,
            Stroke = Theme.Hair,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
        };

        // The outer border is the 3px focus halo behind the well.
        Content = _well;
        Padding = 3;
        StrokeThickness = 0;
        StrokeShape = new RoundRectangle { CornerRadius = 13 };
        BackgroundColor = Colors.Transparent;

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => BeginEdit();
        _well.GestureRecognizers.Add(tap);

        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => { _hovered = true; Paint(); };
        pointer.PointerExited += (_, _) => { _hovered = false; Paint(); };
        _well.GestureRecognizers.Add(pointer);

        SetUrl("");
    }

    public void BeginEdit()
    {
        _display.IsVisible = false;
        Editor.IsVisible = true;
        Editor.Focus();
        Editor.CursorPosition = 0;
        Editor.SelectionLength = Editor.Text?.Length ?? 0;
    }

    /// <summary>Shows the committed address. Leaves the editor alone while the user is typing.</summary>
    public void SetUrl(string url)
    {
        if (url == _url)
        {
            return;
        }
        _url = url;
        if (!Editor.IsFocused)
        {
            Editor.Text = url;
            Editor.IsVisible = url.Length == 0;
            _display.IsVisible = !Editor.IsVisible;
        }
        _display.FormattedText = Segments(url);

        var secure = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        _security.Content = url.Length == 0 ? null
            : secure ? Icons.Make(Icons.Lock, Theme.Accent)
            : Icons.Make(Icons.Shield, Theme.Muted);
        SemanticProperties.SetDescription(_security, url.Length == 0 ? null : secure ? "Secure connection" : "Connection not secure");
    }

    private static FormattedString Segments(string url)
    {
        var text = new FormattedString();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.IsFile)
        {
            text.Spans.Add(new Span { Text = url, TextColor = Theme.Text });
            return text;
        }
        var path = uri.PathAndQuery + uri.Fragment;
        text.Spans.Add(new Span { Text = uri.Scheme + "://", TextColor = Theme.Faint });
        text.Spans.Add(new Span { Text = uri.Authority, TextColor = Theme.Text });
        text.Spans.Add(new Span { Text = path == "/" ? "" : path, TextColor = Theme.Muted });
        return text;
    }

    private void Paint()
    {
        var focused = Editor.IsFocused;
        _well.Stroke = focused ? Theme.Accent : _hovered ? Theme.Strong : Theme.Hair;
        BackgroundColor = focused ? Theme.AccentBg : Colors.Transparent;
    }
}
