// SPDX-License-Identifier: Apache-2.0
using System.Text;

namespace Starling.Headless;

/// <summary>
/// Reports the root record of the Program Status Protocol (OSC 7501).
/// See https://www.superlogical.com/rex/docs/build/program-status.
/// </summary>
internal static class ProgramStatus
{
    private const int MaxMessageBytes = 2048;

    public const string Idle = "\e]7501;state=idle:app=starling\e\\";

    /// <summary>Removes every record on the terminal, not only this program's.</summary>
    public const string Clear = "\e]7501;state=clear\e\\";

    public static string Working(string message) => Format("working", message);

    public static string Done(string message) => Format("done", message);

    public static string Error(string message) => Format("error", message);

    /// <summary>
    /// Writes <paramref name="sequence"/> to stderr unless stderr is redirected,
    /// so pipes and log files never receive escape bytes.
    /// </summary>
    /// <remarks>
    /// The protocol lets a program report without a feature query because
    /// terminals must ignore unknown OSC sequences.
    /// </remarks>
    public static void Write(string sequence)
    {
        if (Console.IsErrorRedirected)
        {
            return;
        }

        Console.Error.Write(sequence);
        Console.Error.Flush();
    }

    private static string Format(string state, string message) =>
        $"\e]7501;state={state}:app=starling:msg={Convert.ToBase64String(EncodeMessage(message))}\e\\";

    // A terminal discards the whole report if the decoded text has a control
    // character or exceeds the decoded size limit.
    private static byte[] EncodeMessage(string message)
    {
        var builder = new StringBuilder(message.Length);
        foreach (var rune in message.EnumerateRunes())
        {
            builder.Append(Rune.IsControl(rune) ? new Rune(' ') : rune);
        }

        var bytes = Encoding.UTF8.GetBytes(builder.ToString());
        if (bytes.Length <= MaxMessageBytes)
        {
            return bytes;
        }

        var length = MaxMessageBytes;
        while ((bytes[length] & 0xC0) == 0x80)
        {
            length--;
        }

        return bytes[..length];
    }
}
