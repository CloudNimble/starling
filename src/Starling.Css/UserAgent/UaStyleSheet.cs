using Starling.Css.Parser;

namespace Starling.Css.UserAgent;

public static class UaStyleSheet
{
    public const string Source = """
        html, body, div, section, article, main, header, footer, nav, aside,
        p, h1, h2, h3, h4, h5, h6, blockquote, pre, address, figure, figcaption,
        ul, ol, menu, li, dl, dt, dd, form, fieldset, legend, caption {
          display: block;
        }

        /* Table elements. Starling does not have a table formatting context yet
           (display:
           table / table-row / table-cell with column-width resolution, row
           grouping, border-collapse, etc.) is not yet implemented. To keep the
           common legacy-footer pattern (Google's footer:
           <table><tr><td>...</td><td>...</td></tr></table>) from collapsing
           into a vertical stack, we approximate the visual outcome by having
           cells flow as `inline-block`s inside a block-level row. Cells get a
           minimal 1px padding to mirror the historical UA spacing browsers
           apply (`border-spacing: 2px` plus cell padding). Replace this block
           when a proper table formatting context lands. */
        table { display: block; border-spacing: 0; }
        thead, tbody, tfoot { display: block; }
        tr { display: block; }
        td, th { display: inline-block; padding: 1px; vertical-align: top; }

        head, title, meta, link, style, script {
          display: none;
        }

        /* CSS Shadow 1 §4.1.1: a slot generates no box of its own. */
        slot { display: contents; }

        /* WHATWG HTML §15.3.1 "Hidden elements": when the scripting flag is
           enabled the UA sheet applies `noscript { display: none !important; }`.
           Starling's engine always runs JavaScript (scripting enabled), and the
           HTML parser already turns <noscript> contents into inert raw text in
           that mode, so the element and its raw-text child must not render. */
        noscript {
          display: none;
        }

        /* WHATWG HTML §15.3.1: the hidden attribute. These are plain UA
           declarations, so author CSS such as `[hidden] { display: block }`
           still shows the element. until-found keeps the box and hides only
           its contents; embed keeps a zero-size inline box. */
        [hidden]:not([hidden=until-found i]):not(embed) { display: none; }
        [hidden=until-found i]:not(embed) { content-visibility: hidden; }
        embed[hidden] { display: inline; height: 0px; width: 0px; }

        /* WHATWG HTML §15.4.1: a poster or video frame is contained and centred. */
        video { object-fit: contain; }

        body {
          margin: 8px;
          /* No background-color, color or font: per the HTML UA stylesheet
             body sets only its margin. The white page comes from the canvas,
             and body inherits color and font from the root element. */
        }

        p { margin: 1em 0; }
        h1 { display: block; font-size: 2em; margin: 0.67em 0; font-weight: 700; }
        h2 { display: block; font-size: 1.5em; margin: 0.83em 0; font-weight: 700; }
        h3 { display: block; font-size: 1.17em; margin: 1em 0; font-weight: 700; }
        h4 { display: block; margin: 1.33em 0; font-weight: 700; }
        h5 { display: block; font-size: 0.83em; margin: 1.67em 0; font-weight: 700; }
        h6 { display: block; font-size: 0.67em; margin: 2.33em 0; font-weight: 700; }
        ul, ol, menu { margin: 1em 0; padding-left: 40px; }
        /* CSS Lists 3 §2 / HTML §15.3.4 UA defaults. list-style-type inherits,
           so setting it on the container reaches every <li> descendant. */
        ul, menu { list-style-type: disc; }
        ol { list-style-type: decimal; }
        li { display: list-item; }
        /* Nested list marker types (HTML rendering §15.3.4). */
        ul ul { list-style-type: circle; }
        ul ul ul { list-style-type: square; }
        hr {
          display: block;
          margin: 0.5em 0;
          border-style: solid;
          border-color: #888888;
          border-width: 1px 0 0 0;
        }
        a { color: blue; text-decoration: underline; }
        u, ins { text-decoration: underline; }
        s, strike, del { text-decoration: line-through; }
        b, strong { font-weight: 700; }

        /* HTML §15.3.13: <details>/<summary> defaults. Each is block-level, and
           a closed <details> renders only its <summary> child — every other
           descendant is hidden until the element is opened. Without this rule
           authoring frameworks that rely on `<details>` for collapsible nav
           groups (Astro Starlight, Docusaurus, MkDocs Material, etc.) end up
           rendering every collapsed sub-tree at once because the children
           inherit the parent's flow. */
        details, summary { display: block; }
        details:not([open]) > :not(summary) { display: none; }
        i, em, cite { font-style: italic; }
        pre { white-space: pre; font-family: monospace; }

        /* HTML4 presentational tags. Legacy pages (notably google.com) still
           emit these, so the UA sheet has to render them sensibly even though
           they're deprecated in favour of CSS. We map the structural part to
           CSS here; the per-attribute styling (e.g. `<font color>`) is a
           separate, larger job. */
        center { display: block; text-align: center; }
        font { display: inline; }
        nobr { white-space: nowrap; }
        tt, code, kbd, samp { font-family: monospace; }

        /* Form controls. Real browsers render these as platform-native widgets;
           we approximate with CSS so an unstyled `<input>`/`<button>` shows up
           as a recognisable box. Author CSS still overrides everything here. */
        input, button, select, textarea {
          display: inline-block;
          font-family: sans-serif;
          font-size: 10pt;
          color: black;
          background-color: white;
          /* Chrome's text field is 2px inset border plus 1px 2px padding, and
             its native widget paints a thin border. A 1px border with 2px 3px
             padding keeps both the edge widths and that look; buttons below
             do the same against Chrome's 2px border and 1px 6px padding. */
          border: 1px solid #767676;
          padding: 2px 3px;
          margin: 0;
          appearance: auto;
        }
        /* HTML §15.3.10 and §15.5.16: controls do not inherit these. */
        input, button, select, textarea {
          letter-spacing: initial;
          word-spacing: initial;
          line-height: initial;
          text-transform: initial;
          text-indent: initial;
          text-shadow: initial;
        }
        button, input[type="submit"], input[type="button"], input[type="reset"] {
          background-color: #efefef;
          padding: 2px 7px;
          text-align: center;
        }
        input[type="hidden"] { display: none; }
        /* Chrome: range and file controls have no padding or border, a range
           has a 2px margin, and a color well is a 50x27 border box. */
        input[type="range"], input[type="file"] {
          padding: 0;
          border: none;
        }
        input[type="range"] { margin: 2px; }
        input[type="color"] {
          width: 50px;
          height: 27px;
          padding: 1px 2px;
          box-sizing: border-box;
        }

        /* HTML §15.3.11 and Chrome: buttons, selects and check controls size
           their border box; text fields and textareas keep content-box. */
        button, input[type="submit"], input[type="button"], input[type="reset"],
        input[type="checkbox"], input[type="radio"], select {
          box-sizing: border-box;
        }

        /* Checkbox / radio widgets: a fixed square hit target (about the 13px
           native size), padding stripped so the glyph geometry the painter
           draws (check mark / dot) fills the border box predictably.
           border-radius:50% turns the radio's border into the outer circle. */
        input[type="checkbox"], input[type="radio"] {
          width: 13px;
          height: 13px;
          padding: 0;
        }
        input[type="radio"] { border-radius: 50%; }

        /* <textarea> is multi-line; we don't have multi-line content layout
           for inline-block yet, so it ends up looking like a wide single-line
           field. Monospace matches platform default and helps users tell
           textareas from inputs visually. */
        textarea {
          padding: 2px;
          font-family: monospace;
        }

        /* <select>: without JS we can't actually open a dropdown. Approximate
           the closed state by showing only the first option as its label. */
        select { padding: 1px 16px 1px 4px; }
        option { display: none; }
        select > option:first-child { display: inline; }

        /* Muted disabled state. We don't track focus/active/checked yet, but
           the :disabled selector matches the HTML attribute today. */
        input:disabled, button:disabled, select:disabled, textarea:disabled {
          color: #777;
          background-color: #efefef;
          border-color: #c0c0c0;
        }
        """;

    public static StyleSheet Parse() => CssParser.ParseStyleSheet(Source, StyleOrigin.UserAgent);
}
