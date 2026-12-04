// SPDX-License-Identifier: Apache-2.0
using Starling.Engine;

namespace Starling.Native;

/// <summary>Why a session call failed. The values are the STARLING_ERROR_* constants in starling.h.</summary>
internal enum NativeErrorCode
{
    None = 0,
    Other = 1,
    Stopped = 2,
    NoPage = 3,
    NoTextFocus = 4,
    BufferTooSmall = 5,
}

/// <summary>One failed call. Code and text are stored together so a reader on another thread sees a matching pair.</summary>
internal sealed record NativeFailure(NativeErrorCode Code, string Message)
{
    public static NativeFailure From(Exception ex)
    {
        var cause = ex.GetBaseException();
        var code = cause switch
        {
            NoPageLoadedException => NativeErrorCode.NoPage,
            NoTextControlFocusedException => NativeErrorCode.NoTextFocus,
            BufferTooSmallException => NativeErrorCode.BufferTooSmall,
            _ => NativeErrorCode.Other,
        };
        return new NativeFailure(code, cause.Message);
    }
}

#pragma warning disable RCS1194 // Internal to this library; only the export helpers construct it.
internal sealed class BufferTooSmallException(string message) : Exception(message);
#pragma warning restore RCS1194
