// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom;

/// <summary>The table API of HTML §4.9: <c>table</c>, its sections, rows and cells.</summary>
public static class HtmlTableMembers
{
    extension(Element element)
    {
        /// <summary>The first <c>caption</c> child of the table, or null.</summary>
        public Element? TableCaption
        {
            get => FirstHtmlChild(element, "caption");
            set
            {
                RemoveFirstHtmlChild(element, "caption");
                if (value is not null)
                {
                    element.PreInsert(value, element.FirstChild);
                }
            }
        }

        public Element CreateTableCaption()
        {
            if (FirstHtmlChild(element, "caption") is { } caption)
            {
                return caption;
            }

            var created = CreateHtml(element, "caption");
            element.InsertBefore(created, element.FirstChild);
            return created;
        }

        public void DeleteTableCaption() => RemoveFirstHtmlChild(element, "caption");

        /// <summary>The first <c>thead</c> child of the table, or null.</summary>
        /// <exception cref="DomException">HierarchyRequestError when the new value is not a <c>thead</c>.</exception>
        public Element? TableHead
        {
            get => FirstHtmlChild(element, "thead");
            set
            {
                RequireSection(value, "thead");
                RemoveFirstHtmlChild(element, "thead");
                if (value is not null)
                {
                    element.PreInsert(value, FirstChildAfterCaptionAndColgroups(element));
                }
            }
        }

        public Element CreateTableHead()
        {
            if (FirstHtmlChild(element, "thead") is { } head)
            {
                return head;
            }

            var created = CreateHtml(element, "thead");
            element.InsertBefore(created, FirstChildAfterCaptionAndColgroups(element));
            return created;
        }

        public void DeleteTableHead() => RemoveFirstHtmlChild(element, "thead");

        /// <summary>The first <c>tfoot</c> child of the table, or null.</summary>
        /// <exception cref="DomException">HierarchyRequestError when the new value is not a <c>tfoot</c>.</exception>
        public Element? TableFoot
        {
            get => FirstHtmlChild(element, "tfoot");
            set
            {
                RequireSection(value, "tfoot");
                RemoveFirstHtmlChild(element, "tfoot");
                if (value is not null)
                {
                    element.PreInsert(value, null);
                }
            }
        }

        public Element CreateTableFoot()
        {
            if (FirstHtmlChild(element, "tfoot") is { } foot)
            {
                return foot;
            }

            var created = CreateHtml(element, "tfoot");
            element.AppendChild(created);
            return created;
        }

        public void DeleteTableFoot() => RemoveFirstHtmlChild(element, "tfoot");

        public IEnumerable<Element> TableBodies => HtmlChildren(element, "tbody");

        /// <summary>Inserts a new <c>tbody</c> after the last <c>tbody</c> child, or at the end.</summary>
        public Element CreateTableBody()
        {
            Node? reference = null;
            for (var child = element.LastChild; child is not null; child = child.PreviousSibling)
            {
                if (IsHtml(child, "tbody"))
                {
                    reference = child.NextSibling;
                    break;
                }
            }

            var created = CreateHtml(element, "tbody");
            element.InsertBefore(created, reference);
            return created;
        }

        /// <summary>The rows of the table: <c>thead</c> rows, then body rows, then <c>tfoot</c> rows.</summary>
        public IEnumerable<Element> TableRows => TableRowList(element);

        /// <summary>Inserts a new row at <paramref name="index"/>; -1 appends.</summary>
        /// <exception cref="DomException">IndexSizeError when the index is below -1 or above the row count.</exception>
        public Element InsertTableRow(int index)
        {
            var rows = TableRowList(element);
            if (index < -1 || index > rows.Count)
            {
                throw IndexSize(index, rows.Count);
            }

            var row = CreateHtml(element, "tr");
            if (rows.Count == 0)
            {
                Element? lastBody = null;
                for (var child = element.LastChild; child is not null; child = child.PreviousSibling)
                {
                    if (IsHtml(child, "tbody"))
                    {
                        lastBody = (Element)child;
                        break;
                    }
                }

                if (lastBody is null)
                {
                    lastBody = CreateHtml(element, "tbody");
                    lastBody.AppendChild(row);
                    element.AppendChild(lastBody);
                }
                else
                {
                    lastBody.AppendChild(row);
                }
            }
            else if (index == -1 || index == rows.Count)
            {
                rows[^1].ParentNode!.AppendChild(row);
            }
            else
            {
                rows[index].ParentNode!.InsertBefore(row, rows[index]);
            }

            return row;
        }

        /// <summary>Removes the row at <paramref name="index"/>; -1 removes the last row.</summary>
        /// <exception cref="DomException">IndexSizeError when the index is below -1 or not below the row count.</exception>
        public void DeleteTableRow(int index) => DeleteAt(TableRowList(element), index);

        public IEnumerable<Element> SectionRows => HtmlChildren(element, "tr");

        /// <summary>Inserts a new row at <paramref name="index"/>; -1 appends.</summary>
        /// <exception cref="DomException">IndexSizeError when the index is below -1 or above the row count.</exception>
        public Element InsertSectionRow(int index) => InsertAt(element, HtmlChildren(element, "tr"), index, "tr");

        /// <summary>Removes the row at <paramref name="index"/>; -1 removes the last row.</summary>
        /// <exception cref="DomException">IndexSizeError when the index is below -1 or not below the row count.</exception>
        public void DeleteSectionRow(int index) => DeleteAt(HtmlChildren(element, "tr"), index);

        /// <summary>The index of the row in its table's rows, or -1 when it has no table.</summary>
        public int RowIndex
        {
            get
            {
                var parent = element.ParentNode;
                if (IsHtml(parent, "table"))
                {
                    return IndexOf(TableRowList((Element)parent!), element);
                }

                if (IsSection(parent) && IsHtml(parent!.ParentNode, "table"))
                {
                    return IndexOf(TableRowList((Element)parent.ParentNode!), element);
                }

                return -1;
            }
        }

        /// <summary>The index of the row in its parent table or section, or -1.</summary>
        public int SectionRowIndex
        {
            get
            {
                var parent = element.ParentNode;
                if (IsHtml(parent, "table"))
                {
                    return IndexOf(TableRowList((Element)parent!), element);
                }

                return IsSection(parent) ? IndexOf(HtmlChildren((Element)parent!, "tr"), element) : -1;
            }
        }

        public IEnumerable<Element> RowCells => Cells(element);

        /// <summary>Inserts a new <c>td</c> at <paramref name="index"/>; -1 appends.</summary>
        /// <exception cref="DomException">IndexSizeError when the index is below -1 or above the cell count.</exception>
        public Element InsertRowCell(int index) => InsertAt(element, Cells(element), index, "td");

        /// <summary>Removes the cell at <paramref name="index"/>; -1 removes the last cell.</summary>
        /// <exception cref="DomException">IndexSizeError when the index is below -1 or not below the cell count.</exception>
        public void DeleteRowCell(int index) => DeleteAt(Cells(element), index);

        /// <summary>The index of the cell in its parent row's cells, or -1 when the parent is not a row.</summary>
        public int CellIndex => IsHtml(element.ParentNode, "tr") ? IndexOf(Cells((Element)element.ParentNode!), element) : -1;
    }

    private static bool IsHtml(Node? node, string localName) =>
        node is Element candidate && candidate.Namespace == Element.HtmlNamespace && candidate.LocalName == localName;

    private static bool IsSection(Node? node) => IsHtml(node, "thead") || IsHtml(node, "tbody") || IsHtml(node, "tfoot");

    private static Element? FirstHtmlChild(Element parent, string localName)
    {
        for (var child = parent.FirstChild; child is not null; child = child.NextSibling)
        {
            if (IsHtml(child, localName))
            {
                return (Element)child;
            }
        }

        return null;
    }

    private static List<Element> HtmlChildren(Element parent, string localName)
    {
        var list = new List<Element>();
        for (var child = parent.FirstChild; child is not null; child = child.NextSibling)
        {
            if (IsHtml(child, localName))
            {
                list.Add((Element)child);
            }
        }

        return list;
    }

    private static List<Element> Cells(Element row)
    {
        var list = new List<Element>();
        for (var child = row.FirstChild; child is not null; child = child.NextSibling)
        {
            if (IsHtml(child, "td") || IsHtml(child, "th"))
            {
                list.Add((Element)child);
            }
        }

        return list;
    }

    private static List<Element> TableRowList(Element table)
    {
        var rows = new List<Element>();
        AddSectionRows(table, "thead", rows);
        for (var child = table.FirstChild; child is not null; child = child.NextSibling)
        {
            if (IsHtml(child, "tr"))
            {
                rows.Add((Element)child);
            }
            else if (IsHtml(child, "tbody"))
            {
                rows.AddRange(HtmlChildren((Element)child, "tr"));
            }
        }

        AddSectionRows(table, "tfoot", rows);
        return rows;
    }

    private static void AddSectionRows(Element table, string section, List<Element> rows)
    {
        for (var child = table.FirstChild; child is not null; child = child.NextSibling)
        {
            if (IsHtml(child, section))
            {
                rows.AddRange(HtmlChildren((Element)child, "tr"));
            }
        }
    }

    private static Node? FirstChildAfterCaptionAndColgroups(Element table)
    {
        for (var child = table.FirstChild; child is not null; child = child.NextSibling)
        {
            if (child is Element && !IsHtml(child, "caption") && !IsHtml(child, "colgroup"))
            {
                return child;
            }
        }

        return null;
    }

    private static void RemoveFirstHtmlChild(Element parent, string localName)
    {
        if (FirstHtmlChild(parent, localName) is { } child)
        {
            parent.RemoveChild(child);
        }
    }

    private static void RequireSection(Element? value, string localName)
    {
        if (value is not null && !IsHtml(value, localName))
        {
            throw DomException.Create("HierarchyRequestError", $"The new value is not a {localName} element.");
        }
    }

    private static Element CreateHtml(Element context, string localName)
    {
        var document = context.OwnerDocument ?? throw new InvalidOperationException("An element always has a node document.");
        return document.CreateElement(localName, Element.HtmlNamespace);
    }

    private static Element InsertAt(Element parent, List<Element> items, int index, string localName)
    {
        if (index < -1 || index > items.Count)
        {
            throw IndexSize(index, items.Count);
        }

        var created = CreateHtml(parent, localName);
        parent.InsertBefore(created, index == -1 || index == items.Count ? null : items[index]);
        return created;
    }

    private static void DeleteAt(List<Element> items, int index)
    {
        if (index == -1)
        {
            if (items.Count == 0)
            {
                return;
            }

            index = items.Count - 1;
        }
        else if (index < -1 || index >= items.Count)
        {
            throw IndexSize(index, items.Count);
        }

        var target = items[index];
        target.ParentNode?.RemoveChild(target);
    }

    private static int IndexOf(List<Element> items, Element element)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (ReferenceEquals(items[i], element))
            {
                return i;
            }
        }

        return -1;
    }

    private static DomException IndexSize(int index, int count) =>
        DomException.Create("IndexSizeError", $"The index {index} is outside the range -1 to {count}.");
}
