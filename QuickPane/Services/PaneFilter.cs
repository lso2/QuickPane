// PaneFilter.cs
// Purpose: the text typed into one pane's search box, and the test a row's name has to pass.
// Reason: each pane has its own text. Typing in one window leaves the other panes and the next dialog as they are.
// Defines: PaneFilter.
// Doc: docs/notes/QuickPane/Services/PaneFilter.cs.md
using System;

namespace QuickPane.Services
{
    /// <summary>Sections do not read this while building. The pane applies it to the rows they have built.</summary>
    internal sealed class PaneFilter
    {
        private string _text = "";

        public event Action Changed;

        public string Text
        {
            get { return _text; }
            set
            {
                var v = (value ?? "").Trim();
                if (string.Equals(v, _text, StringComparison.Ordinal)) return;
                _text = v;
                var h = Changed;
                if (h != null) h();
            }
        }

        public bool Active { get { return _text.Length > 0; } }

        /// <summary>True when a row's label should stay visible. An empty filter matches everything.</summary>
        public bool Matches(string label)
        {
            if (_text.Length == 0) return true;
            if (string.IsNullOrEmpty(label)) return false;
            return label.IndexOf(_text, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
