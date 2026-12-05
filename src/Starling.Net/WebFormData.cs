// SPDX-License-Identifier: Apache-2.0
using System.Text;
using Starling.Url;

namespace Starling.Net;

public sealed class WebFormData
{
    public abstract class Entry
    {
        private Entry(string name) => Name = name;
        public string Name
        {
            get;
        }

        public sealed class Text(string name, string value) : Entry(name)
        {
            public string Value { get; } = value;
        }

        public sealed class Binary(string name, WebBlob value, string? fileName) : Entry(name)
        {
            public WebBlob Value { get; } = value;
            public string FileName { get; } = fileName ?? (value as WebFile)?.Name ?? "blob";
        }
    }

    private readonly List<Entry> _entries = [];
    public IReadOnlyList<Entry> Entries => _entries;

    public void Append(Entry entry) => _entries.Add(entry);

    public void Append(string name, string value) => Append(new Entry.Text(name, value));
    public void Append(string name, WebBlob value, string? filename) => Append(new Entry.Binary(name, value, filename));

    public void Set(string name, string value) => Set(new Entry.Text(name, value));
    public void Set(string name, WebBlob value, string? filename) => Set(new Entry.Binary(name, value, filename));

    public void Set(Entry entry)
    {
        Delete(entry.Name);
        Append(entry);
    }

    public void Delete(string name) => _entries.RemoveAll(e => e.Name == name);
    public bool Has(string name) => _entries.Exists(e => e.Name == name);
    public Entry? Get(string name) => _entries.Find(e => e.Name == name);

    public IEnumerable<Entry> GetAll(string name)
    {
        foreach (var entry in _entries)
        {
            if (entry.Name == name)
            {
                yield return entry;
            }
        }
    }

    public static WebFormData Parse(string body)
    {
        var form = new WebFormData();
        foreach (var (name, value) in UrlSearchParams.ParseForm(body))
        {
            form.Append(new Entry.Text(name, value));
        }

        return form;
    }

    public byte[] SerializeMultipart(out string contentType)
    {
        var boundary = "----starling-formdata-" + Guid.NewGuid().ToString("N");
        contentType = "multipart/form-data; boundary=" + boundary;
        using var stream = new MemoryStream();
        foreach (var entry in _entries)
        {
            WriteAscii("--" + boundary + "\r\nContent-Disposition: form-data; name=\"" + Escape(entry.Name) + "\"");
            switch (entry)
            {
                case Entry.Binary file:
                    WriteAscii("; filename=\"" + Escape(file.FileName) + "\"\r\n");
                    if (file.Value.Type.Length > 0)
                    {
                        WriteAscii("Content-Type: " + file.Value.Type + "\r\n");
                    }

                    WriteAscii("\r\n");
                    stream.Write(file.Value.Bytes.Span);
                    break;
                case Entry.Text text:
                    WriteAscii("\r\n\r\n");
                    stream.Write(Encoding.UTF8.GetBytes(text.Value));
                    break;
            }

            WriteAscii("\r\n");
        }

        WriteAscii("--" + boundary + "--\r\n");
        return stream.ToArray();

        void WriteAscii(string text) => stream.Write(Encoding.ASCII.GetBytes(text));
        // HTML "multipart/form-data encoding algorithm": names and filenames escape LF, CR and quote.
        static string Escape(string text) => text
            .Replace("\n", "%0A", StringComparison.Ordinal)
            .Replace("\r", "%0D", StringComparison.Ordinal)
            .Replace("\"", "%22", StringComparison.Ordinal);
    }
}
