// SPDX-License-Identifier: Apache-2.0
namespace Starling.Engine;

// Each type has one meaning, so the standard constructor set would only invite unrelated messages.
#pragma warning disable RCS1194

/// <summary>Thrown by a <see cref="PageSession"/> call that needs a page before one is loaded.</summary>
public sealed class NoPageLoadedException() : InvalidOperationException("No page is loaded.");

/// <summary>Thrown by <see cref="PageSession.TypeTextAsync"/> when no text control has focus.</summary>
public sealed class NoTextControlFocusedException(string message) : InvalidOperationException(message);
#pragma warning restore RCS1194
