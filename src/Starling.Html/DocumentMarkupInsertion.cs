// SPDX-License-Identifier: Apache-2.0
using Starling.Dom;

namespace Starling.Html;

/// <summary>HTML §8.4 <c>Document</c> dynamic markup insertion members.</summary>
public static class DocumentMarkupInsertion
{
    extension(Document document)
    {
        /// <summary>HTML §8.4.1 <c>document.open()</c> with no arguments or
        /// two ignored ones.</summary>
        public Document Open()
        {
            using var reactions = new CustomElementReactionScope(document);
            return DynamicMarkupInsertion.For(document).Open();
        }

        /// <summary>HTML §8.4.2 <c>document.close()</c>.</summary>
        public void Close()
        {
            using var reactions = new CustomElementReactionScope(document);
            DynamicMarkupInsertion.For(document).Close();
        }

        /// <summary>HTML §8.4.3 <c>document.write()</c> and, with
        /// <paramref name="lineFeed"/>, <c>writeln()</c>: the arguments are
        /// joined and written as one string.</summary>
        public void Write(IReadOnlyList<string> text, bool lineFeed)
        {
            ArgumentNullException.ThrowIfNull(text);
            var joined = string.Concat(text);
            using var reactions = new CustomElementReactionScope(document);
            DynamicMarkupInsertion.For(document).Write(lineFeed ? joined + "\n" : joined);
        }
    }
}
