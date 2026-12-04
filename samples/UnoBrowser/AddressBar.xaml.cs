// SPDX-License-Identifier: Apache-2.0
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Starling.Samples.UnoBrowser;

/// <summary>
/// The URL well. At rest it shows the address in segments: faint scheme, full host, muted path.
/// Clicking it swaps in an editor.
/// </summary>
public sealed partial class AddressBar : UserControl
{
    private string _url = "";
    private bool _editing;
    private bool _hovered;

    public AddressBar()
    {
        InitializeComponent();

        Well.PointerEntered += (_, _) =>
        {
            _hovered = true;
            Paint();
        };
        Well.PointerExited += (_, _) =>
        {
            _hovered = false;
            Paint();
        };
        Well.Tapped += (_, _) =>
        {
            if (!_editing)
            {
                BeginEdit();
            }
        };

        Editor.GotFocus += (_, _) =>
        {
            _editing = true;
            ShowEditor(true);
            Paint();
        };
        Editor.LostFocus += (_, _) =>
        {
            _editing = false;
            ShowEditor(_url.Length == 0);
            Paint();
        };
        Editor.AddHandler(KeyDownEvent, new KeyEventHandler(OnEditorKeyDown), handledEventsToo: true);

        // The control takes focus only to pull it out of the editor, then drops out of the tab order again.
        LostFocus += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, this))
            {
                IsTabStop = false;
            }
        };
    }

    /// <summary>Raised with the trimmed editor text when the user presses Enter.</summary>
    public event EventHandler<string>? Submitted;

    public void BeginEdit()
    {
        ShowEditor(true);
        Editor.Focus(FocusState.Programmatic);
        Editor.SelectAll();
    }

    /// <summary>Shows the committed address. Leaves the editor alone while the user is typing.</summary>
    public void SetUrl(string url)
    {
        if (url == _url)
        {
            return;
        }

        _url = url;
        if (!_editing)
        {
            Editor.Text = url;
            ShowEditor(url.Length == 0);
        }

        ShowSegments(url);

        var secure = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        LockIcon.Visibility = url.Length > 0 && secure ? Visibility.Visible : Visibility.Collapsed;
        ShieldIcon.Visibility = url.Length > 0 && !secure ? Visibility.Visible : Visibility.Collapsed;
        if (url.Length == 0)
        {
            Security.ClearValue(AutomationProperties.NameProperty);
        }
        else
        {
            AutomationProperties.SetName(Security, secure ? "Secure connection" : "Connection not secure");
        }
    }

    private void OnEditorKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            var text = Editor.Text.Trim();
            if (text.Length > 0)
            {
                LeaveEdit();
                Submitted?.Invoke(this, text);
            }
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Editor.Text = _url;
            LeaveEdit();
        }
    }

    // WinUI has no way to unfocus an element, so focus moves to this control instead.
    private void LeaveEdit()
    {
        _editing = false;
        IsTabStop = true;
        Focus(FocusState.Programmatic);
        ShowEditor(_url.Length == 0);
        Paint();
    }

    private void ShowEditor(bool editor)
    {
        Editor.Visibility = editor ? Visibility.Visible : Visibility.Collapsed;
        Display.Visibility = editor ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowSegments(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.IsFile)
        {
            SchemeRun.Text = "";
            HostRun.Text = url;
            PathRun.Text = "";
            return;
        }

        var path = uri.PathAndQuery + uri.Fragment;
        SchemeRun.Text = uri.Scheme + "://";
        HostRun.Text = uri.Authority;
        PathRun.Text = path == "/" ? "" : path;
    }

    private void Paint()
    {
        var stroke = _editing ? "AccentBrush" : _hovered ? "StrongBrush" : "HairBrush";
        Well.BorderBrush = (Brush)Application.Current.Resources[stroke];
        Halo.Background = _editing
            ? (Brush)Application.Current.Resources["AccentBgBrush"]
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }
}
