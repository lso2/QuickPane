// RowBorder.cs
// Purpose: the part of a folder row that is clicked and takes the keyboard focus, with a name for screen readers.
// Reason: a plain Border has no name there, and pressing the arrow keys in the pane says nothing.
// Defines: RowBorder.
// Doc: docs/notes/QuickPane/UI/RowBorder.cs.md
using System;
using System.Collections.Generic;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace QuickPane.UI
{
    internal sealed class RowBorder : Border
    {
        private readonly string _name;
        private readonly Action _activate;

        /// <param name="activate">What clicking the row does.</param>
        public RowBorder(string name, Action activate)
        {
            _name = name;
            _activate = activate;
        }

        protected override AutomationPeer OnCreateAutomationPeer() { return new Peer(this); }

        private sealed class Peer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            private readonly RowBorder _row;

            public Peer(RowBorder row) : base(row) { _row = row; }

            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.ListItem; }
            protected override string GetClassNameCore() { return nameof(RowBorder); }
            protected override string GetNameCore() { return _row._name; }

            // The label inside the row has the same text as the row's name.
            protected override List<AutomationPeer> GetChildrenCore() { return null; }

            public override object GetPattern(PatternInterface pattern)
            {
                return pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern);
            }

            public void Invoke() { Dispatcher.BeginInvoke(_row._activate); }
        }
    }
}
