using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Aga.Controls.Tree;

namespace DocSets
{
    internal sealed class PinnedItemsPanel : UserControl
    {
        private readonly TreeModel _treeModel = new TreeModel();
        private readonly TableLayoutPanel _layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2
        };
        private readonly Button _open = new Button { Text = "Открыть в окне", AutoSize = true, Enabled = false };
        private readonly Dictionary<string, PinnedItemWindow> _windows =
            new Dictionary<string, PinnedItemWindow>(StringComparer.OrdinalIgnoreCase);
        private DocSetsViewModel _model;
        private DocSetsWinFormsControl _owner;
        private TreeViewAdv _tree;

        public PinnedItemsPanel()
        {
            _layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _layout.Controls.Add(_open, 0, 0);
            Controls.Add(_layout);
            _open.Click += async (_, __) => await OpenSelectedAsync();
        }

        public void Attach(DocSetsViewModel model, DocSetsWinFormsControl owner)
        {
            if (!ReferenceEquals(_owner, owner))
            {
                if (_owner != null) _owner.CurrentCommentItemChanged -= OnCurrentItemChanged;
                _owner = owner;
                if (_owner != null) _owner.CurrentCommentItemChanged += OnCurrentItemChanged;
                if (_tree == null && owner != null)
                {
                    _tree = owner.CreatePinTree(_treeModel);
                    _tree.SelectionChanged += (_, __) => UpdateOpenButton();
                    _layout.Controls.Add(_tree, 0, 1);
                }
            }
            if (!ReferenceEquals(_model, model))
            {
                if (_model != null) _model.TreeChanged -= OnTreeChanged;
                _model = model;
                if (_model != null) _model.TreeChanged += OnTreeChanged;
            }
            RefreshPins();
        }

        private void OnCurrentItemChanged(DocumentItem item)
        {
            if (!IsDisposed) _owner?.MirrorPinTreeSelection(item);
        }

        private DocumentItem SelectedPin => (_tree?.SelectedNode?.Tag as BookmarkTreeNode)?.Item;

        private void UpdateOpenButton() => _open.Enabled = SelectedPin != null;

        public void RefreshPins()
        {
            if (IsDisposed || Disposing) return;
            var pins = _model?.PinRoot?.Children
                .Where(pin => _model.ResolvePin(pin) != null).ToArray() ?? Array.Empty<DocumentItem>();
            _owner?.RefreshPinTree(_treeModel, pins);
            UpdateOpenButton();

            foreach (var pair in _windows.ToArray())
            {
                var entry = pins.FirstOrDefault(pin => pin.Id == pair.Key);
                if (entry == null) pair.Value.Close();
            }
        }

        public async Task CommitPendingEditsAsync()
        {
            foreach (var window in _windows.Values.ToArray())
                if (!window.IsDisposed) await window.CommitPendingEditAsync();
        }

        private void OnTreeChanged(object sender, DocumentTreeChangedEventArgs args)
        {
            if (IsDisposed || !IsHandleCreated || args == null) return;
            if (args.Kind == DocumentTreeChangeKind.PropertyChanged &&
                args.PropertyName == nameof(DocumentItem.IsMultiSelected)) return;
            var root = _model?.PinRoot;
            if (root == null) return;
            if (args.Kind != DocumentTreeChangeKind.Reset &&
                !ReferenceEquals(args.OldParent, root) &&
                !ReferenceEquals(args.NewParent, root) &&
                (args.Item == null || !(_model.IsPinned(args.Item) || args.Item.IsPinItem))) return;
            if (InvokeRequired) BeginInvoke(new Action(RefreshPins));
            else RefreshPins();
        }

        private async Task OpenSelectedAsync()
        {
            var pin = SelectedPin;
            var item = _model?.ResolvePin(pin);
            if (item == null) return;
            if (_windows.TryGetValue(pin.Id, out var existing))
            {
                if (existing.WindowState == FormWindowState.Minimized)
                    existing.WindowState = FormWindowState.Normal;
                existing.Activate();
                return;
            }

            var window = new PinnedItemWindow();
            _windows.Add(pin.Id, window);
            window.FormClosed += (_, __) => _windows.Remove(pin.Id);
            try
            {
                await window.AttachAsync(_model, _owner, item);
                if (!window.IsDisposed && !IsDisposed)
                    window.Show((IWin32Window)FindForm() ?? this);
            }
            catch (Exception exception)
            {
                _windows.Remove(pin.Id);
                window.Dispose();
                DocSetsLog.Current.Error("Pin", "Не удалось открыть окно закреплённой заметки.", exception);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_model != null) _model.TreeChanged -= OnTreeChanged;
                if (_owner != null) _owner.CurrentCommentItemChanged -= OnCurrentItemChanged;
                foreach (var window in _windows.Values.ToArray()) window.Dispose();
                _windows.Clear();
            }
            base.Dispose(disposing);
        }

        private sealed class PinnedItemWindow : Form
        {
            private readonly DocSetsJoditCommentWindowControl _editor =
                new DocSetsJoditCommentWindowControl { Dock = DockStyle.Fill, FollowSelection = false };
            private readonly CheckBox _stayOnTop = new CheckBox { Text = "Поверх окон", AutoSize = true };
            private bool _closing;
            private bool _closeCommitted;

            public PinnedItemWindow()
            {
                Text = "DocSets — Pin";
                AutoScaleMode = AutoScaleMode.Dpi;
                AutoScaleDimensions = new SizeF(96, 96);
                Font = SystemFonts.MessageBoxFont;
                ClientSize = new Size(640, 450);
                StartPosition = FormStartPosition.CenterParent;
                ShowInTaskbar = false;

                var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
                bar.Controls.Add(_stayOnTop);
                Controls.Add(_editor);
                Controls.Add(bar);
                _stayOnTop.CheckedChanged += (_, __) => TopMost = _stayOnTop.Checked;
                FormClosing += OnFormClosing;
            }

            public Task AttachAsync(DocSetsViewModel model, DocSetsWinFormsControl owner, DocumentItem item)
                => _editor.AttachAsync(model, owner, item);

            public Task CommitPendingEditAsync() => _editor.CommitPendingEditBeforeCloseAsync();

            private async void OnFormClosing(object sender, FormClosingEventArgs args)
            {
                if (_closeCommitted || args.CloseReason != CloseReason.UserClosing) return;
                args.Cancel = true;
                if (_closing) return;
                _closing = true;
                try
                {
                    await CommitPendingEditAsync();
                    if (IsDisposed) return;
                    _closeCommitted = true;
                    if (IsHandleCreated) BeginInvoke(new Action(Close));
                    else Dispose();
                }
                catch (Exception exception)
                {
                    DocSetsLog.Current.Error("Pin", "Не удалось сохранить заметку при закрытии окна.", exception);
                }
                finally { _closing = false; }
            }
        }
    }
}
