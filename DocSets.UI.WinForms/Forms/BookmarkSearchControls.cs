using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DocSets
{
    internal sealed class BookmarkSearchResultsControl : UserControl
    {
        private readonly SearchListView list = new SearchListView();
        private readonly Label status = new Label();
        private readonly Button showAll = new Button();
        private IReadOnlyList<BookmarkSearchResult> results = Array.Empty<BookmarkSearchResult>();
        private bool updating;
        internal static readonly (string Key, string Caption, int Width, Func<BookmarkSearchResult, string> Value)[] Columns =
        {
            ("tree", "Путь в дереве", 210, result => result.TreePath),
            ("bookmark", "Закладка", 150, result => result.Item?.Name),
            ("field", "Где", 85, result => result.FieldName),
            ("path", "Path", 230, result => result.Item?.Path),
            ("snippet", "Фрагмент", 320, result => result.Snippet),
            ("created", BookmarkDateFields.CreatedCaption, 145, result => BookmarkDateFields.Format(result.Item?.CreatedAtUtc)),
            ("modified", BookmarkDateFields.ModifiedCaption, 145, result => BookmarkDateFields.Format(result.Item?.ModifiedAtUtc)),
            ("lastOpened", BookmarkDateFields.LastOpenedCaption, 165, result => BookmarkDateFields.Format(result.Item?.LastOpenedAtUtc))
        };
        private readonly List<ColumnLayout> _columnLayout = new List<ColumnLayout>();
        private readonly ContextMenuStrip _columnMenu = new ContextMenuStrip();
        private bool _updatingColumns;
        private int selectedResultIndex = -1;
        private int currentDisplayLimit = int.MaxValue;

        public event Action<int, BookmarkSearchResult> ResultActivated;
        public event EventHandler ShowAllRequested;
        public event EventHandler ColumnLayoutChanged;
        public event EventHandler SortChanged;
        internal string SortColumn { get; private set; }
        internal bool SortDescending { get; private set; }

        public BookmarkSearchResultsControl(bool showAllButton)
        {
            Dock = DockStyle.Fill;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = Padding.Empty };
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            list.Dock = DockStyle.Fill;
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.GridLines = false;
            list.AllowColumnReorder = !showAllButton;
            RestoreColumns(null, null, false);
            if (!showAllButton)
            {
                list.HeaderMenuRequested += (key, point) =>
                {
                    PopulateColumnMenu(_columnMenu, key);
                    _columnMenu.Show(list, point);
                };
                list.ColumnReordered += (_, e) => MoveVisibleColumn(e.OldDisplayIndex, e.NewDisplayIndex, rebuild: false);
                list.ColumnWidthChanged += (_, e) =>
                {
                    if (_updatingColumns) return;
                    var column = list.Columns[e.ColumnIndex];
                    _columnLayout.First(layout => layout.Key == column.Name).Width =
                        DpiService.ScaleBetween(column.Width, DeviceDpi, 96);
                    ColumnLayoutChanged?.Invoke(this, EventArgs.Empty);
                };
                list.ColumnClick += (_, e) =>
                {
                    var key = list.Columns[e.Column].Name;
                    SetSort(key != SortColumn ? key : SortDescending ? null : key, key == SortColumn && !SortDescending);
                };
            }
            list.SelectedIndexChanged += (_, __) => ActivateSelected();
            list.ItemActivate += (_, __) => ActivateSelected();
            root.Controls.Add(list, 0, 0);

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Padding = new Padding(3) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            showAll.Text = "Показать все…";
            showAll.AutoSize = true;
            showAll.Visible = showAllButton;
            showAll.Click += (_, __) => ShowAllRequested?.Invoke(this, EventArgs.Empty);
            footer.Controls.Add(status, 0, 0);
            footer.Controls.Add(showAll, 1, 0);
            root.Controls.Add(footer, 0, 1);
            Controls.Add(root);
        }

        private IEnumerable<ColumnLayout> VisibleColumns => _columnLayout.Where(column => column.IsVisible);

        internal void RestoreColumns(IEnumerable<ColumnLayout> saved, string sortColumn, bool descending)
        {
            _columnLayout.Clear();
            var ordered = (saved ?? Enumerable.Empty<ColumnLayout>()).Where(column => column != null)
                .OrderBy(column => column.Order).ToList();
            foreach (var column in ordered)
                if (Columns.Any(definition => definition.Key == column.Key) &&
                    _columnLayout.All(layout => layout.Key != column.Key))
                    _columnLayout.Add(new ColumnLayout { Key = column.Key, Width = column.Width, IsVisible = column.IsVisible });
            foreach (var definition in Columns)
                if (_columnLayout.All(column => column.Key != definition.Key))
                    _columnLayout.Add(new ColumnLayout { Key = definition.Key, Width = definition.Width, IsVisible = true });
            if (!VisibleColumns.Any()) _columnLayout[0].IsVisible = true;
            SortColumn = Columns.Any(column => column.Key == sortColumn) ? sortColumn : null;
            SortDescending = SortColumn != null && descending;
            RefreshColumns();
        }

        internal List<ColumnLayout> CaptureColumns()
            => _columnLayout.Select((column, index) => new ColumnLayout
                { Key = column.Key, Width = column.Width, Order = index, IsVisible = column.IsVisible }).ToList();

        private void RefreshColumns()
        {
            _updatingColumns = true;
            try
            {
                list.Columns.Clear();
                foreach (var column in VisibleColumns)
                {
                    var caption = Columns.First(definition => definition.Key == column.Key).Caption;
                    list.Columns.Add(column.Key, caption + SortIndicator(column.Key), DpiService.Scale(this, column.Width));
                }
                SetResults(results, selectedResultIndex, currentDisplayLimit);
            }
            finally { _updatingColumns = false; }
        }

        private void MoveVisibleColumn(int from, int to, bool rebuild)
        {
            if (_updatingColumns || from == to) return;
            var visible = VisibleColumns.ToList();
            if (from < 0 || from >= visible.Count || to < 0 || to >= visible.Count) return;
            var moved = visible[from];
            var destination = _columnLayout.IndexOf(visible[to]);
            _columnLayout.Remove(moved);
            _columnLayout.Insert(destination, moved);
            if (rebuild) RefreshColumns();
            ColumnLayoutChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            RefreshColumns();
        }

        private string SortIndicator(string key) => key == SortColumn ? (SortDescending ? " ▼" : " ▲") : "";

        private void SetSort(string key, bool descending)
        {
            if (key == SortColumn && descending == SortDescending) return;
            SortColumn = key;
            SortDescending = key != null && descending;
            foreach (ColumnHeader column in list.Columns)
                column.Text = Columns.First(definition => definition.Key == column.Name).Caption + SortIndicator(column.Name);
            SortChanged?.Invoke(this, EventArgs.Empty);
        }

        internal IEnumerable<BookmarkSearchResult> OrderResults(IEnumerable<BookmarkSearchResult> source)
        {
            if (SortColumn == null) return source;
            if (SortColumn == "created" || SortColumn == "modified" || SortColumn == "lastOpened")
            {
                DateTimeOffset? Date(BookmarkSearchResult result) => SortColumn == "created" ? result.Item?.CreatedAtUtc
                    : SortColumn == "modified" ? result.Item?.ModifiedAtUtc : result.Item?.LastOpenedAtUtc;
                var withMissingLast = source.OrderBy(result => !Date(result).HasValue);
                return SortDescending ? withMissingLast.ThenByDescending(Date) : withMissingLast.ThenBy(Date);
            }

            var value = Columns.First(column => column.Key == SortColumn).Value;
            return SortDescending ? source.OrderByDescending(value, StringComparer.CurrentCultureIgnoreCase)
                : source.OrderBy(value, StringComparer.CurrentCultureIgnoreCase);
        }

        internal void PopulateColumnMenu(ContextMenuStrip menu, string clickedKey = null)
        {
            foreach (var old in menu.Items.Cast<ToolStripItem>().ToArray()) old.Dispose();
            menu.Items.Clear();
            var visible = VisibleColumns.ToList();
            foreach (var column in _columnLayout)
            {
                var item = new ToolStripMenuItem(Columns.First(definition => definition.Key == column.Key).Caption)
                {
                    Checked = column.IsVisible,
                    CheckOnClick = true,
                    Enabled = !column.IsVisible || visible.Count > 1
                };
                item.Click += (_, __) =>
                {
                    column.IsVisible = item.Checked;
                    RefreshColumns();
                    ColumnLayoutChanged?.Invoke(this, EventArgs.Empty);
                    var canHide = VisibleColumns.Skip(1).Any();
                    foreach (var choice in menu.Items.OfType<ToolStripMenuItem>().Take(_columnLayout.Count))
                        choice.Enabled = !choice.Checked || canHide;
                };
                menu.Items.Add(item);
            }

            menu.Items.Add(new ToolStripSeparator());
            var showAllColumns = new ToolStripMenuItem("Показать все колонки") { Enabled = visible.Count != _columnLayout.Count };
            showAllColumns.Click += (_, __) =>
            {
                foreach (var column in _columnLayout) column.IsVisible = true;
                RefreshColumns();
                ColumnLayoutChanged?.Invoke(this, EventArgs.Empty);
            };
            menu.Items.Add(showAllColumns);
            var index = visible.FindIndex(column => column.Key == clickedKey);
            if (index >= 0)
            {
                menu.Items.Add(new ToolStripSeparator());
                var left = new ToolStripMenuItem("Сдвинуть колонку влево") { Enabled = index > 0 };
                left.Click += (_, __) => MoveVisibleColumn(index, index - 1, rebuild: true);
                var right = new ToolStripMenuItem("Сдвинуть колонку вправо") { Enabled = index < visible.Count - 1 };
                right.Click += (_, __) => MoveVisibleColumn(index, index + 1, rebuild: true);
                menu.Items.Add(left);
                menu.Items.Add(right);
                menu.Items.Add(new ToolStripSeparator());
                AddSortItem("По возрастанию", clickedKey, false);
                AddSortItem("По убыванию", clickedKey, true);
            }
            AddSortItem("Без сортировки", null, false);

            void AddSortItem(string caption, string key, bool descending)
            {
                var item = new ToolStripMenuItem(caption) { Checked = key == SortColumn && descending == SortDescending };
                item.Click += (_, __) => SetSort(key, descending);
                menu.Items.Add(item);
            }
        }

        private IEnumerable<string> GetColumnValues(BookmarkSearchResult result)
            => list.Columns.Cast<ColumnHeader>()
                .Select(column => Columns.First(definition => definition.Key == column.Name).Value(result) ?? string.Empty);

        internal void RefreshItem(DocumentItem item)
        {
            foreach (ListViewItem row in list.Items)
            {
                var result = results[(int)row.Tag];
                if (!ReferenceEquals(result.Item, item)) continue;
                var column = 0;
                foreach (var value in GetColumnValues(result))
                    row.SubItems[column++].Text = value;
            }
        }
        public void SetResults(IReadOnlyList<BookmarkSearchResult> value, int selectedIndex, int displayLimit = int.MaxValue)
        {
            results = value ?? Array.Empty<BookmarkSearchResult>();
            selectedResultIndex = selectedIndex;
            currentDisplayLimit = displayLimit;
            updating = true;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                var count = Math.Min(results.Count, Math.Max(0, displayLimit));
                for (var index = 0; index < count; index++)
                {
                    var result = results[index];
                    var item = new ListViewItem(GetColumnValues(result).DefaultIfEmpty(string.Empty).ToArray()) { Tag = index };
                    list.Items.Add(item);
                }
                if (selectedIndex >= 0 && selectedIndex < list.Items.Count)
                {
                    list.Items[selectedIndex].Selected = true;
                    list.Items[selectedIndex].Focused = true;
                    list.EnsureVisible(selectedIndex);
                }
                status.Text = count < results.Count ? $"Показано {count} из {results.Count}" : $"Найдено: {results.Count}";
            }
            finally { list.EndUpdate(); updating = false; }
        }

        public void SelectResult(int selectedIndex, bool ensureVisible)
        {
            selectedResultIndex = selectedIndex;
            if (selectedIndex < 0 || selectedIndex >= list.Items.Count) return;
            updating = true;
            try
            {
                foreach (var item in list.SelectedItems.Cast<ListViewItem>().ToArray()) item.Selected = false;
                list.Items[selectedIndex].Selected = true;
                list.Items[selectedIndex].Focused = true;
                if (ensureVisible) list.EnsureVisible(selectedIndex);
            }
            finally { updating = false; }
        }

        public void FocusResults() { list.Focus(); }

        private void ActivateSelected()
        {
            if (updating || _updatingColumns || list.SelectedItems.Count == 0) return;
            var index = (int)list.SelectedItems[0].Tag;
            if (index >= 0 && index < results.Count) ResultActivated?.Invoke(index, results[index]);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _columnMenu.Dispose();
            base.Dispose(disposing);
        }

        private sealed class SearchListView : ListView
        {
            internal event Action<string, Point> HeaderMenuRequested;

            protected override void WndProc(ref Message message)
            {
                const int contextMenu = 0x007B;
                const int getHeader = 0x101F;
                const int hitTest = 0x1206;
                if (message.Msg == contextMenu && HeaderMenuRequested != null)
                {
                    var position = unchecked((int)message.LParam.ToInt64());
                    if (position != -1)
                    {
                        var screen = new Point((short)position, (short)(position >> 16));
                        var header = SendMessage(Handle, getHeader, IntPtr.Zero, IntPtr.Zero);
                        var hit = new HeaderHitTest { Point = screen };
                        if (header != IntPtr.Zero && ScreenToClient(header, ref hit.Point))
                        {
                            var index = SendMessage(header, hitTest, IntPtr.Zero, ref hit).ToInt32();
                            if (index >= 0 && index < Columns.Count)
                            {
                                HeaderMenuRequested(Columns[index].Name, PointToClient(screen));
                                return;
                            }
                        }
                    }
                }
                base.WndProc(ref message);
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct HeaderHitTest
            {
                public Point Point;
                public uint Flags;
                public int Item;
            }

            [DllImport("user32.dll", EntryPoint = "SendMessageW")]
            private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

            [DllImport("user32.dll", EntryPoint = "SendMessageW")]
            private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, ref HeaderHitTest lParam);

            [DllImport("user32.dll")]
            private static extern bool ScreenToClient(IntPtr handle, ref Point point);
        }
    }

    internal sealed class BookmarkSearchPanel : UserControl
    {
        private readonly TextBox query = new TextBox();
        private readonly ComboBox scope = new ComboBox();
        private readonly Button columnsButton = new Button { Text = "Колонки ▼", AutoSize = true };
        private readonly ContextMenuStrip columnsDropDown = new ContextMenuStrip { AutoClose = true, ShowCheckMargin = true, ShowImageMargin = false, Padding = Padding.Empty };
        private bool suppressColumnsButtonClick;
        private readonly CheckBox names = new CheckBox { Text = "Названия", Checked = true, AutoSize = true };
        private readonly CheckBox symbols = new CheckBox { Text = "Символы", Checked = true, AutoSize = true };
        private readonly CheckBox content = new CheckBox { Text = "Заметки", Checked = true, AutoSize = true };
        private readonly CheckBox matchCase = new CheckBox { Text = "Aa", Appearance = Appearance.Button, AutoSize = true };
        private readonly CheckBox wholeWord = new CheckBox { Text = "|w|", Appearance = Appearance.Button, AutoSize = true };
        private readonly CheckBox regex = new CheckBox { Text = "Regex", Appearance = Appearance.Button, AutoSize = true };
        private readonly Button previous = new Button();
        private readonly Button next = new Button();
        private readonly Label searchIcon = new Label();
        private readonly ToolTip toolTip = new ToolTip();
        public BookmarkSearchResultsControl Results { get; } = new BookmarkSearchResultsControl(false);
        public event EventHandler SearchChanged;
        public event EventHandler PreviousRequested;
        public event EventHandler NextRequested;

        public BookmarkSearchPanel()
        {
            Dock = DockStyle.Fill;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(3) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var searchRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            searchIcon.Size = DpiService.Scale(this, new Size(24, 24));
            searchIcon.Margin = new Padding(0, 2, 2, 0);
            searchIcon.ImageAlign = ContentAlignment.MiddleCenter;
            toolTip.SetToolTip(searchIcon, "Найти");
            query.Width = DpiService.Scale(this, 230);
            query.Margin = new Padding(0, 3, 3, 0);
            previous.Size = DpiService.Scale(this, new Size(27, 27));
            previous.Margin = Padding.Empty;
            next.Size = DpiService.Scale(this, new Size(27, 27));
            next.Margin = Padding.Empty;
            var separator = new Label { Text = "|", AutoSize = true, Padding = new Padding(4, 5, 4, 0) };
            ApplyNavigationImages();
            previous.Click += (_, __) => PreviousRequested?.Invoke(this, EventArgs.Empty);
            next.Click += (_, __) => NextRequested?.Invoke(this, EventArgs.Empty);
            toolTip.SetToolTip(previous, "Предыдущий результат");
            toolTip.SetToolTip(next, "Следующий результат");
            toolTip.SetToolTip(matchCase, "Учитывать регистр");
            toolTip.SetToolTip(wholeWord, "Только целые слова");
            toolTip.SetToolTip(regex, "Регулярное выражение");
            searchRow.Controls.Add(searchIcon);
            searchRow.Controls.Add(query);
            searchRow.Controls.Add(previous);
            searchRow.Controls.Add(next);
            searchRow.Controls.Add(separator);
            searchRow.Controls.Add(matchCase);
            searchRow.Controls.Add(wholeWord);
            searchRow.Controls.Add(regex);

            var filterRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = Padding.Empty };
            filterRow.Controls.Add(names);
            filterRow.Controls.Add(symbols);
            filterRow.Controls.Add(content);
            scope.DropDownStyle = ComboBoxStyle.DropDownList;
            scope.Items.Add("В текущей группе");
            scope.Items.Add("Во всех группах");
            scope.SelectedIndex = 0;
            scope.Width = DpiService.Scale(this, 150);
            scope.Margin = new Padding(12, 1, 0, 0);
            filterRow.Controls.Add(scope);
            ConfigureColumnsDropDown();
            columnsButton.Margin = new Padding(6, 1, 0, 0);
            columnsButton.Click += ColumnsButton_Click;
            columnsButton.MouseDown += (_, __) =>
            {
                if (!columnsDropDown.Visible) return;
                suppressColumnsButtonClick = true;
                columnsDropDown.Close(ToolStripDropDownCloseReason.CloseCalled);
            };
            filterRow.Controls.Add(columnsButton);

            root.Controls.Add(searchRow, 0, 0);
            root.Controls.Add(filterRow, 0, 1);
            root.Controls.Add(Results, 0, 2);
            Controls.Add(root);

            query.AllowDrop = true;
            query.DragEnter += SearchDragEnter;
            query.DragOver += SearchDragEnter;
            query.DragDrop += SearchDragDrop;
            query.TextChanged += Changed;
            scope.SelectedIndexChanged += Changed;
            names.CheckedChanged += Changed;
            symbols.CheckedChanged += Changed;
            content.CheckedChanged += Changed;
            matchCase.CheckedChanged += Changed;
            wholeWord.CheckedChanged += Changed;
            regex.CheckedChanged += Changed;
        }
        private void ConfigureColumnsDropDown()
        {
            columnsDropDown.Closed += (_, e) =>
            {
                if (e.CloseReason == ToolStripDropDownCloseReason.AppClicked &&
                    columnsButton.RectangleToScreen(columnsButton.ClientRectangle).Contains(Cursor.Position))
                    suppressColumnsButtonClick = true;
            };
        }
        private void ColumnsButton_Click(object sender, EventArgs e)
        {
            if (suppressColumnsButtonClick)
            {
                suppressColumnsButtonClick = false;
                return;
            }
            if (columnsDropDown.Visible)
            {
                columnsDropDown.Close();
                return;
            }
            Results.PopulateColumnMenu(columnsDropDown);
            columnsDropDown.Show(columnsButton, new Point(0, columnsButton.Height));
        }
        public string Query { get => query.Text ?? string.Empty; set { if (query.Text != value) query.Text = value ?? string.Empty; } }
        public BookmarkSearchRequest CreateRequest() => new BookmarkSearchRequest
        {
            Query = Query,
            Scope = scope.SelectedIndex == 1 ? BookmarkSearchScope.AllGroups : BookmarkSearchScope.CurrentGroup,
            SearchNames = names.Checked,
            SearchSymbolsAndPaths = symbols.Checked,
            SearchContent = content.Checked,
            MatchCase = matchCase.Checked,
            MatchWholeWord = wholeWord.Checked,
            UseRegularExpressions = regex.Checked
        };
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            ApplyDpiMetrics();
        }

        private void ApplyDpiMetrics()
        {
            searchIcon.Size = DpiService.Scale(this, new Size(24, 24));
            query.Width = DpiService.Scale(this, 230);
            previous.Size = DpiService.Scale(this, new Size(27, 27));
            next.Size = DpiService.Scale(this, new Size(27, 27));
            scope.Width = DpiService.Scale(this, 150);
            ApplyNavigationImages();
        }

        private void ApplyNavigationImages()
        {
            previous.Image = IconProvider.Get(AppIcon.NvUp, this, 16);
            next.Image = IconProvider.Get(AppIcon.NvDown, this, 16);
            searchIcon.Image = IconProvider.Get(AppIcon.Find, this, 16);
        }
        public void EnsureSymbolsAndPathsEnabled() { symbols.Checked = true; }
        public void FocusQuery() { query.Focus(); query.SelectAll(); }
        internal static bool TryGetDroppedQuery(IDataObject data, out string value)
        {
            value = null;
            if (DocumentLinkService.TryGetLink(data, out var link))
                value = link.Kind == DocumentLinkKind.Symbol && !string.IsNullOrWhiteSpace(link.Target) ? link.Target : link.Caption ?? link.Target;
            else if (data?.GetDataPresent(DataFormats.UnicodeText) == true)
                value = data.GetData(DataFormats.UnicodeText) as string;
            else if (data?.GetDataPresent(DataFormats.Text) == true)
                value = data.GetData(DataFormats.Text) as string;

            value = (value ?? string.Empty).Trim();
            return value.Length > 0;
        }

        private void SearchDragEnter(object sender, DragEventArgs e)
        {
            e.Effect = TryGetDroppedQuery(e.Data, out _) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void SearchDragDrop(object sender, DragEventArgs e)
        {
            if (!TryGetDroppedQuery(e.Data, out var value)) return;
            Query = value;
            query.Focus();
            query.SelectAll();
        }

        private void Changed(object sender, EventArgs e) => SearchChanged?.Invoke(this, EventArgs.Empty);
    }
}
