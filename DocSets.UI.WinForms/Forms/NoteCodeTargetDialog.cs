using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DocSets
{
    internal sealed class NoteCodeTargetDialog : Form
    {
        private readonly ListView _list = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
            MultiSelect = false, HideSelection = false
        };

        private NoteCodeTargetDialog(IReadOnlyList<NoteCodeTarget> targets)
        {
            Text = "Выбор объявления";
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            Font = SystemFonts.MessageBoxFont;
            ClientSize = new Size(820, 310);
            MinimumSize = new Size(460, 220);

            _list.Columns.Add("Символ", 280);
            _list.Columns.Add("Проект", 110);
            _list.Columns.Add("Файл", 350);
            _list.Columns.Add("Строка", 60);
            foreach (var target in targets)
            {
                var row = new ListViewItem(new[] { target.Symbol, target.Project, target.Path, target.Line.ToString() })
                {
                    Tag = target
                };
                _list.Items.Add(row);
            }
            _list.KeyDown += (_, args) =>
            {
                if (args.KeyCode != Keys.Enter) return;
                args.SuppressKeyPress = true;
                ConfirmSelection();
            };
            _list.DoubleClick += (_, __) => ConfirmSelection();
            Shown += (_, __) =>
            {
                _list.Items[0].Selected = true;
                _list.Items[0].Focused = true;
                _list.Focus();
            };

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft
            };
            var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true };
            var open = new Button { Text = "Перейти", AutoSize = true };
            open.Click += (_, __) => ConfirmSelection();
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(open);
            Controls.Add(_list);
            Controls.Add(buttons);
            AcceptButton = open;
            CancelButton = cancel;
        }

        private NoteCodeTarget SelectedTarget { get; set; }

        private void ConfirmSelection()
        {
            if (_list.SelectedItems.Count != 1) return;
            SelectedTarget = (NoteCodeTarget)_list.SelectedItems[0].Tag;
            DialogResult = DialogResult.OK;
        }

        internal static NoteCodeTarget Choose(IWin32Window owner, IReadOnlyList<NoteCodeTarget> targets)
        {
            using (var dialog = new NoteCodeTargetDialog(targets))
                return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedTarget : null;
        }
    }
}
