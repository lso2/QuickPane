// RowCache.cs
// Purpose: the rows a section has on screen, by key, for using an unchanged row again in the next build.
// Reason: a change to 1 pin redraws 1 group. The other rows keep their open subtrees and their place on screen.
// Defines: RowCache.
// Doc: docs/notes/QuickPane/UI/RowCache.cs.md
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace QuickPane.UI
{
    /// <summary>One build is a Begin, an Add for each row in order, and an End that hands them over.</summary>
    internal sealed class RowCache
    {
        private sealed class Row
        {
            public string Shows;
            public UIElement Element;
        }

        private Dictionary<string, Row> _onScreen = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, Row> _next;
        private List<UIElement> _order;

        public void Begin()
        {
            _next = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
            _order = new List<UIElement>();
        }

        /// <summary>Add a row. The element on screen is used again when it still shows the same thing.</summary>
        /// <param name="key">What the row stands for. The second row with the same key gets its own.</param>
        /// <param name="shows">Everything the row draws, in one string.</param>
        public UIElement Add(string key, string shows, Func<UIElement> build)
        {
            while (_next.ContainsKey(key)) key += "+";
            Row row;
            if (!_onScreen.TryGetValue(key, out row) || row.Shows != shows)
                row = new Row { Shows = shows, Element = build() };
            _next[key] = row;
            _order.Add(row.Element);
            return row.Element;
        }

        /// <summary>The rows of this build in order. Rows of the last build that were not added again are let go.</summary>
        public List<UIElement> End()
        {
            var rows = _order;
            _onScreen = _next;
            _next = null;
            _order = null;
            return rows;
        }

        public void End(Panel panel) { UiHelpers.SetChildren(panel, End()); }
    }
}
