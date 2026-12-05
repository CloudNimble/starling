// SPDX-License-Identifier: Apache-2.0
using AwesomeAssertions;
using Starling.Spec;

namespace Starling.Bindings.Tests;

[TestClass]
public sealed class HtmlTableBindingTests
{
    private const string Spec = "html";
    private const string Base = "https://html.spec.whatwg.org/multipage/tables.html";

    private static string[] Run(string script)
    {
        using var page = new SessionPage();
        page.Run("""
            function code(run) { try { run(); return 'ok'; } catch (e) { return e.name; } }
            function tags(list) { return Array.prototype.map.call(list, function (e) { return e.localName + (e.id ? '#' + e.id : ''); }).join(','); }
            function make(html) { var t = document.createElement('table'); t.innerHTML = html; return t; }
            """ + script);
        page.Errors.Should().BeEmpty();
        return page.Log;
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-table-caption", "4.9.1 caption")]
    public void Caption_is_the_first_caption_child_and_setting_it_replaces_that_child()
    {
        Run("""
            var t = make('<tr><td></td></tr>');
            log(t.caption);
            var c = t.createCaption();
            log(t.firstChild === c && t.caption === c && t.createCaption() === c);
            var other = document.createElement('caption');
            t.caption = other;
            log(tags(t.children) + ' ' + (c.parentNode === null) + ' ' + (t.firstChild === other));
            t.caption = null;
            log(t.caption + ' ' + tags(t.children));
            t.deleteCaption();
            log(code(function () { t.caption = document.createElement('div'); }));
            """).Should().Equal("null", "true", "caption,tbody true true", "null tbody", "TypeError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-table-thead", "4.9.1 tHead")]
    public void THead_goes_after_captions_and_colgroups_and_rejects_other_sections()
    {
        Run("""
            var t = make('<caption></caption><colgroup></colgroup><tbody></tbody>');
            var head = t.createTHead();
            log(tags(t.children) + ' ' + (t.tHead === head) + ' ' + (t.createTHead() === head));
            log(code(function () { t.tHead = document.createElement('tbody'); }));
            log(code(function () { t.tHead = document.createElement('tfoot'); }));
            var replacement = document.createElement('thead');
            t.tHead = replacement;
            log(tags(t.children) + ' ' + (head.parentNode === null));
            t.deleteTHead();
            log(t.tHead + ' ' + tags(t.children));
            """).Should().Equal(
                "caption,colgroup,thead,tbody true true",
                "HierarchyRequestError",
                "HierarchyRequestError",
                "caption,colgroup,thead,tbody true",
                "null caption,colgroup,tbody");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-table-tfoot", "4.9.1 tFoot")]
    public void TFoot_is_appended_last()
    {
        Run("""
            var t = make('<tbody></tbody>');
            var foot = t.createTFoot();
            t.appendChild(document.createElement('tbody'));
            log(tags(t.children) + ' ' + (t.createTFoot() === foot));
            var other = document.createElement('tfoot');
            t.tFoot = other;
            log(tags(t.children) + ' ' + (t.tFoot === other));
            log(code(function () { t.tFoot = document.createElement('thead'); }));
            t.deleteTFoot();
            log(t.tFoot);
            """).Should().Equal("tbody,tfoot,tbody true", "tbody,tbody,tfoot true", "HierarchyRequestError", "null");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-table-createtbody", "4.9.1 createTBody")]
    public void CreateTBody_inserts_after_the_last_tbody_and_tBodies_is_live()
    {
        Run("""
            var t = make('<thead></thead><tbody id=a></tbody><tfoot></tfoot>');
            var bodies = t.tBodies;
            var created = t.createTBody();
            created.id = 'b';
            log(tags(t.children) + ' ' + bodies.length + ' ' + (bodies instanceof HTMLCollection));
            var empty = document.createElement('table');
            empty.appendChild(document.createElement('caption'));
            empty.createTBody();
            log(tags(empty.children));
            """).Should().Equal("thead,tbody#a,tbody#b,tfoot 2 true", "caption,tbody");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-table-rows", "4.9.1 rows")]
    public void Rows_lists_head_rows_then_body_rows_then_foot_rows()
    {
        Run("""
            var t = make('<tfoot><tr id=f></tr></tfoot><tbody><tr id=b1></tr></tbody><thead><tr id=h></tr></thead><tbody><tr id=b2></tr></tbody>');
            t.appendChild(document.createElement('tr')).id = 'd';
            var rows = t.rows;
            log(tags(rows));
            t.deleteRow(0);
            log(tags(rows));
            t.deleteRow(-1);
            log(tags(rows));
            log(code(function () { t.deleteRow(9); }) + ' ' + code(function () { t.deleteRow(-2); }));
            """).Should().Equal("tr#h,tr#b1,tr#b2,tr#d,tr#f", "tr#b1,tr#b2,tr#d,tr#f", "tr#b1,tr#b2,tr#d", "IndexSizeError IndexSizeError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-table-insertrow", "4.9.1 insertRow")]
    public void InsertRow_creates_a_tbody_when_needed_and_inserts_beside_the_indexed_row()
    {
        Run("""
            var t = document.createElement('table');
            var first = t.insertRow();
            log(tags(t.children) + ' ' + (first.parentNode.localName) + ' ' + (first instanceof HTMLTableRowElement));
            var second = t.insertRow(0);
            log(t.rows[0] === second && t.rows[1] === first);
            var last = t.insertRow(2);
            log(t.rows[2] === last && last.parentNode === first.parentNode);
            log(code(function () { t.insertRow(4); }) + ' ' + code(function () { t.insertRow(-2); }));
            var withBody = make('<tbody id=x></tbody><tbody id=y></tbody>');
            log(withBody.insertRow().parentNode.id);
            t.deleteRow(-1); t.deleteRow(-1); t.deleteRow(-1);
            t.deleteRow(-1);
            log(t.rows.length);
            """).Should().Equal("tbody tbody true", "true", "true", "IndexSizeError IndexSizeError", "y", "0");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-tbody-rows", "4.9.5 HTMLTableSectionElement")]
    public void Section_rows_insert_and_delete_by_index()
    {
        Run("""
            var t = make('<tbody><tr id=a></tr><tr id=b></tr></tbody>');
            var body = t.tBodies[0];
            body.insertBefore(document.createElement('td'), body.lastChild);
            log(tags(body.rows));
            body.insertRow(1).id = 'c';
            body.insertRow().id = 'd';
            log(tags(body.rows));
            body.deleteRow(0);
            body.deleteRow(-1);
            log(tags(body.rows));
            log(code(function () { body.insertRow(5); }) + ' ' + code(function () { body.deleteRow(2); }));
            """).Should().Equal("tr#a,tr#b", "tr#a,tr#c,tr#b,tr#d", "tr#c,tr#b", "IndexSizeError IndexSizeError");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-tr-rowindex", "4.9.8 HTMLTableRowElement")]
    public void Row_indices_count_within_the_table_and_the_section()
    {
        Run("""
            var t = make('<tbody><tr id=b1></tr><tr id=b2></tr></tbody><thead><tr id=h></tr></thead>');
            var b2 = t.querySelector('#b2');
            log(b2.rowIndex + ' ' + b2.sectionRowIndex + ' ' + t.querySelector('#h').rowIndex);
            var loose = document.createElement('tr');
            log(loose.rowIndex + ' ' + loose.sectionRowIndex);
            var div = document.createElement('div');
            div.appendChild(loose);
            log(loose.rowIndex + ' ' + loose.sectionRowIndex);
            var orphanBody = document.createElement('tbody');
            orphanBody.appendChild(document.createElement('tr'));
            orphanBody.appendChild(loose);
            log(loose.rowIndex + ' ' + loose.sectionRowIndex);
            """).Should().Equal("2 1 0", "-1 -1", "-1 -1", "-1 1");
    }

    [SpecFact]
    [Spec(Spec, Base + "#dom-tr-insertcell", "4.9.8 insertCell")]
    public void Cells_insert_and_delete_and_report_their_index()
    {
        Run("""
            var t = make('<tr><th id=a></th><td id=b></td></tr>');
            var row = t.rows[0];
            var cell = row.insertCell(1);
            cell.id = 'c';
            log(tags(row.cells) + ' ' + cell.localName + ' ' + cell.cellIndex + ' ' + (cell instanceof HTMLTableCellElement));
            row.insertCell().id = 'd';
            row.deleteCell(0);
            row.deleteCell(-1);
            log(tags(row.cells));
            log(code(function () { row.insertCell(3); }) + ' ' + code(function () { row.deleteCell(2); }));
            log(document.createElement('td').cellIndex);
            var empty = document.createElement('tr');
            empty.deleteCell(-1);
            log(empty.cells.length);
            """).Should().Equal("th#a,td#c,td#b td 1 true", "td#c,td#b", "IndexSizeError IndexSizeError", "-1", "0");
    }

    [SpecFact]
    [Spec(Spec, Base + "#htmltableelement", "4.9.1 HTMLTableElement")]
    public void Table_members_reject_other_receivers()
    {
        Run("""
            var div = document.createElement('div');
            log(code(function () { HTMLTableElement.prototype.createTHead.call(div); }));
            log(code(function () { Object.getOwnPropertyDescriptor(HTMLTableRowElement.prototype, 'cells').get.call(div); }));
            log('rows' in div);
            """).Should().Equal("TypeError", "TypeError", "false");
    }
}
