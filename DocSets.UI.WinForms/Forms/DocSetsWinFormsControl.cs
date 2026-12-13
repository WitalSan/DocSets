using Aga.Controls.Tree;
using Aga.Controls.Tree.NodeControls;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.Menu;
using WpfCommand = System.Windows.Input.ICommand;

namespace DocSets
{
    public sealed class DocSetsWinFormsControl : UserControl
    {
        public event EventHandler OpenJoditWindowRequested;
        public event Action<DocumentItem> CurrentCommentItemChanged;
        public event Action<DocumentItem, object> CommentContentChanged;
        public event Func<DocumentItem, int, int, int, bool> CommentSearchMatchRequested;
        public event Action<string> ExternalPanelActivationRequested;
        public event EventHandler<ImportSessionCommandEventArgs> ImportSessionCommandRequested;
        private readonly DocSetsViewModel _viewModel;
        private readonly ComboBox _workspaceCombo = new ComboBox();
        private readonly Button _openDocSetButton = new Button();
        private readonly Button _createDocSetButton = new Button();
        private readonly ToolStrip _standardGroupsStrip = new ToolStrip();
        private readonly ToolStrip _groupsStrip = new ToolStrip();
        private readonly ToolStrip _toolStrip = new ToolStrip();
        private readonly ToolStripSplitButton _undoButton = new ToolStripSplitButton();
        private readonly ToolStripSplitButton _redoButton = new ToolStripSplitButton();
        private readonly ToolStripButton _classicActivationButton = new ToolStripButton("Classic");
        private readonly ToolStripButton _clickOpenActivationButton = new ToolStripButton("Click→Open");
        private readonly ToolStripButton _collapseAllButton = new ToolStripButton();
        private readonly ToolStripButton _expandAllButton = new ToolStripButton();
        private readonly ToolStripButton _previousTreeNodeButton = new ToolStripButton();
        private readonly ToolStripButton _nextTreeNodeButton = new ToolStripButton();
        private readonly ToolStripButton _findPreviousButton = new ToolStripButton("<");
        private readonly ToolStripButton _findButton = new ToolStripButton("▼");
        private readonly ToolStripTextBox _searchTextBox = new ToolStripTextBox();
        private readonly ToolStripDropDown _searchDropDown = new ToolStripDropDown();
        private readonly BookmarkSearchResultsControl _popupSearchResults = new BookmarkSearchResultsControl(true);
        private readonly BookmarkSearchPanel _searchPanel = new BookmarkSearchPanel();
        private readonly BookmarkSearchService _bookmarkSearchService = new BookmarkSearchService();
        private readonly ToolStripLabel _findCounterLabel = new ToolStripLabel("0:0");
        private readonly ToolStripButton _findNextButton = new ToolStripButton(">");
        private readonly TreeViewAdv _tree = new TreeViewAdv();
        private TreeViewAdv _pinTree;
        private TreeViewAdv _selectionTree;
        private readonly TreeModel _treeModel = new TreeModel();
        private OverflowNodeTextBox _nameNode;
        private readonly SplitContainer _contentSplit = new SplitContainer();
        private readonly BookmarkPropertiesPanel _propertiesPanel = new BookmarkPropertiesPanel();
        private readonly OptionalPropertiesPanelController _classicProperties;
        private readonly BookmarkPropertiesPanelExperimental _experimentalPropertiesPanel = new BookmarkPropertiesPanelExperimental();
        private readonly TabControl _propertiesTabs = new TabControl();
        private readonly System.Windows.Forms.Timer _propertiesSaveTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _experimentalPropertiesSaveTimer = new System.Windows.Forms.Timer();
        private readonly SemaphoreSlim _commentSaveGate = new SemaphoreSlim(1, 1);
        private CancellationTokenSource _previewCancellation;
        private CancellationTokenSource _experimentalPreviewCancellation;
        private readonly ToolStripButton _togglePropertiesButton = new ToolStripButton("Свойства");
        private readonly ToolStripDropDownButton _panelsButton = new ToolStripDropDownButton("Панели");
        private bool _disposingProperties;
        private readonly Label _statusLabel = new Label();
        private readonly TextBox _filterTextBox = new TextBox();
        private readonly HashSet<BookmarkColor> _filterColors = new HashSet<BookmarkColor>();
        private readonly HashSet<string> _filterTagIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly ToolStripDropDownButton _filterTagsButton = new ToolStripDropDownButton("Теги: без фильтра");
        private readonly Dictionary<BookmarkColor, ToolStripMenuItem> _filterColorMenuItems = new Dictionary<BookmarkColor, ToolStripMenuItem>();
        private readonly FlowLayoutPanel _selectedFilterColorsPanel = new FlowLayoutPanel();
        private readonly ToolStripDropDownButton _filterColorsButton = new ToolStripDropDownButton();
        private readonly CheckBox _recentCurrentSolutionOnly = new CheckBox();
        private ToolStripMenuItem _noColorFilterMenuItem;
        private bool _updatingColorFilter;
        private bool _restoringSplitter;
        private readonly ContextMenuStrip _nodeMenu = new ContextMenuStrip();
        private readonly ContextMenuStrip _headerMenu = new ContextMenuStrip();
        private readonly ContextMenuStrip _groupMenu = new ContextMenuStrip();
        private readonly ToolStripMenuItem _tagsMenu = new ToolStripMenuItem("Tags");
        private ToolStripMenuItem _addSolutionFolderMenuItem;
        private ToolStripMenuItem _addProjectFolderMenuItem;
        private ToolStripMenuItem _addFileFolderMenuItem;
        private ToolStripMenuItem _addClassFolderMenuItem;
        private readonly Dictionary<string, TreeColumn> _columnsByKey = new Dictionary<string, TreeColumn>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<TreeColumn, string> _columnKeys = new Dictionary<TreeColumn, string>();
        private readonly Dictionary<BookmarkColor, ToolStripMenuItem> _colorMenuItems = new Dictionary<BookmarkColor, ToolStripMenuItem>();
        private bool _refreshing;
        private bool _suppressColumnSave;
        private ToolStripControlHost _editingGroupHost;
        private DocumentItem _editingGroupSet;
        private bool _cancelGroupRename;
        private TreeActivationMode _treeActivationMode = TreeActivationMode.ClassicDoubleClickOpen;
        private readonly List<BookmarkSearchResult> _findResults = new List<BookmarkSearchResult>();
        private IReadOnlyList<BookmarkSearchResult> _findMatches = Array.Empty<BookmarkSearchResult>();
        private bool _syncingSearchUi;
        private int _findIndex = -1;
        private bool _selectingFromFind;
        private bool _treeMouseSelectionPending;
        private List<DocumentItem> _treeSelectionBeforeMouseGesture;
        private bool _propertiesVisible = true;
        private bool _showSetsOverview;
        private readonly object _setsOverviewExpansionOwner = new object();
        private readonly Dictionary<object, HashSet<DocumentItem>> _collapsedItemsByView = new Dictionary<object, HashSet<DocumentItem>>();
        private readonly Dictionary<object, HashSet<DocumentItem>> _selectedItemsByView = new Dictionary<object, HashSet<DocumentItem>>();
        private object _renderedExpansionOwner;
        private bool _localStateRestored;
        private bool _externalDocking;
        private const string SetsOverviewTag = "__SETS_OVERVIEW__";
        private const string AddGroupTag = "__ADD_GROUP__";
        private int DpiIconSize => DpiService.IconSize(this);
        private int layoutDpiAtLoad = DpiService.DefaultDpi;

        public DocSetsWinFormsControl(DocSetsViewModel viewModel)
        {
            this._viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
            _classicProperties = new OptionalPropertiesPanelController(_propertiesPanel, this);
            layoutDpiAtLoad = _viewModel.Ui?.LayoutDpi ?? DpiService.DefaultDpi;
            BookmarkTreeNode.PinResolver = _viewModel.ResolvePin;
            BookmarkTreeNode.TagTextResolver = GetTagText;
            BookmarkTreeNode.TagImageResolver = GetTagImage;
            BookmarkTreeNode.PinChecker = _viewModel.IsPinned;
            BookmarkTreeNode.IconSizeResolver = () => DpiIconSize;
            Dock = DockStyle.Fill;
            BuildLayout();
            BuildTree(_tree, _treeModel, _columnsByKey);
            _experimentalPropertiesPanel.AttachSearchTab(_searchPanel);
            _ = _experimentalPropertiesPanel.AttachJoditAsync(_viewModel, this);
            _experimentalPropertiesPanel.ExternalPanelActivationRequested += id =>
                ExternalPanelActivationRequested?.Invoke(id);
            BuildMenus();
            _viewModel.TreeChanged += ViewModel_TreeChanged;
            _viewModel.UndoRedoStateRestored += ViewModel_UndoRedoStateRestored;
            WireEvents();
            ApplyDpiMetrics();
            RefreshAll();
        }

        private void ApplyDpiMetrics()
        {
            var iconSize = DpiIconSize;
            _toolStrip.ImageScalingSize = new Size(iconSize, iconSize);
            _standardGroupsStrip.ImageScalingSize = new Size(iconSize, iconSize);
            _groupsStrip.ImageScalingSize = new Size(iconSize, iconSize);
            _nodeMenu.ImageScalingSize = new Size(iconSize, iconSize);
            _groupMenu.ImageScalingSize = new Size(iconSize, iconSize);
            _filterTagsButton.DropDown.ImageScalingSize = new Size(iconSize, iconSize);
            _workspaceCombo.Width = DpiService.Scale(this, 140);
            ApplySplitDpiMetrics();
            _expandAllButton.Image = IconProvider.Get(AppIcon.ExpandAll, iconSize);
            _collapseAllButton.Image = IconProvider.Get(AppIcon.CollapseAll, iconSize);
            _previousTreeNodeButton.Image = IconProvider.Get(AppIcon.NavigatePrevious, iconSize);
            _nextTreeNodeButton.Image = IconProvider.Get(AppIcon.NavigateNext, iconSize);
            _undoButton.Image = IconProvider.Get(AppIcon.Undo, iconSize);
            _redoButton.Image = IconProvider.Get(AppIcon.Redo, iconSize);
            _findButton.Image = IconProvider.Get(AppIcon.Find, iconSize);
            _findPreviousButton.Image = IconProvider.Get(AppIcon.NvLeft, iconSize);
            _findNextButton.Image = IconProvider.Get(AppIcon.NvRight, iconSize);
            _togglePropertiesButton.Image = IconProvider.Get(AppIcon.Properties, iconSize);
        }

        private void ApplySplitDpiMetrics()
        {
            var oldAvailable = _contentSplit.ClientSize.Height - _contentSplit.SplitterWidth;
            var oldPanel2 = oldAvailable > 0 ? oldAvailable - _contentSplit.SplitterDistance : 0;
            var panel2Ratio = oldAvailable > 0 ? oldPanel2 / (double)oldAvailable : 0.30;
            panel2Ratio = Math.Max(0.10, Math.Min(0.80, panel2Ratio));

            _contentSplit.Panel1MinSize = 0;
            _contentSplit.Panel2MinSize = 0;
            _contentSplit.SplitterWidth = DpiService.Scale(this, 5);

            var available = _contentSplit.ClientSize.Height - _contentSplit.SplitterWidth;
            if (available <= 1) return;

            var desiredPanel1Min = DpiService.Scale(this, 120);
            var desiredPanel2Min = DpiService.Scale(this, 70);
            var panel1Min = Math.Min(desiredPanel1Min, Math.Max(0, available - 1));
            var panel2Min = Math.Min(desiredPanel2Min, Math.Max(0, available - panel1Min));
            if (panel1Min + panel2Min > available)
                panel1Min = Math.Max(0, available - panel2Min);

            var targetPanel2 = (int)Math.Round(available * panel2Ratio);
            targetPanel2 = Math.Max(panel2Min, Math.Min(Math.Max(panel2Min, available - panel1Min), targetPanel2));
            var splitterDistance = Math.Max(panel1Min, Math.Min(available - panel2Min, available - targetPanel2));

            _contentSplit.SplitterDistance = splitterDistance;
            _contentSplit.Panel1MinSize = Math.Min(panel1Min, splitterDistance);
            _contentSplit.Panel2MinSize = Math.Min(panel2Min, available - splitterDistance);
        }
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            var targetDpi = DeviceDpi;
            if (_viewModel.Ui != null && layoutDpiAtLoad != targetDpi)
                _viewModel.Ui.PropertiesPanelHeight = DpiService.ScaleBetween(_viewModel.Ui.PropertiesPanelHeight, layoutDpiAtLoad, targetDpi);
            ApplyDpiMetrics();
            BuildFilterTagMenu();
            RefreshAll();
            layoutDpiAtLoad = targetDpi;
            PerformLayout();
        }
        public DocumentItem CurrentCommentItem => _viewModel.ResolvePin(GetCurrentItem());

        internal void RefreshCommentAfterExternalEdit(DocumentItem changedItem)
        {
            NotifyCommentSaved(changedItem, null);
        }

        internal void NotifyCommentSaved(DocumentItem changedItem, object origin)
        {
            if (changedItem == null) return;
            var current = CurrentCommentItem;
            if (current != null && ReferenceEquals(current, changedItem))
            {
                LoadPropertiesPanel(GetCurrentItem());
                _tree.Invalidate();
                RefreshStatus();
            }
            CommentContentChanged?.Invoke(changedItem, origin);
        }

        internal void FocusCommentEditor()
        {
            Select();
            Focus();
            _experimentalPropertiesPanel.FocusCommentEditor();
        }

        public Task CommitPendingCommentAsync()
            => _experimentalPropertiesPanel.CommitPendingCommentAsync();

        public IReadOnlyDictionary<string, Control> DetachPanelsForExternalDocking()
        {
            if (_externalDocking)
                throw new InvalidOperationException("Панели уже переданы внешнему docking-контейнеру.");

            _externalDocking = true;
            _togglePropertiesButton.Visible = false;
            _panelsButton.Visible = false;
            _propertiesVisible = false;
            _contentSplit.Panel2Collapsed = true;
            return _experimentalPropertiesPanel.DetachPanelsForExternalDocking();
        }

        public Task OpenDocSetFromDialogAsync() => OpenDocSetAsync();
        public Task CreateDocSetFromDialogAsync() => CreateDocSetAsync();

        public async Task SaveAsync()
        {
            await CommitPendingCommentAsync();
            await _viewModel.SaveAsync();
            RefreshAll();
        }

        public void FocusSearch()
        {
            _experimentalPropertiesPanel.ShowSearchTab();
            _searchPanel.FocusQuery();
        }

        public void ExecuteEditorCommand(string command)
            => _experimentalPropertiesPanel.ExecuteEditorCommand(command);

        public void ExecutePanelCommand(string panelId, string command)
        {
            if (string.Equals(panelId, DocSetsPanelIds.Code,
                StringComparison.OrdinalIgnoreCase))
            {
                _experimentalPropertiesPanel.ExecuteCodeCommand(command);
                return;
            }

            if (string.Equals(panelId, DocSetsPanelIds.Tree,
                StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(command, "copy", StringComparison.OrdinalIgnoreCase))
                    Execute(_viewModel.CopySelectedNodesCommand, GetCurrentItem());
                else if (string.Equals(command, "paste", StringComparison.OrdinalIgnoreCase))
                    Execute(_viewModel.PasteNodesCommand, GetCurrentItem());
                return;
            }

            _experimentalPropertiesPanel.ExecuteEditorCommand(command);
        }

        public System.Threading.Tasks.Task AddBookmarkFromEditorAsync()
        {
            var target = _viewModel.SelectedNode;
            if (!_viewModel.AddBookmarkCommand.CanExecute(target))
            {
                return System.Threading.Tasks.Task.CompletedTask;
            }

            _viewModel.AddBookmarkCommand.Execute(target);
            RefreshAll();
            return System.Threading.Tasks.Task.CompletedTask;
        }

        public async System.Threading.Tasks.Task CopyLinkFromEditorAsync(bool fileOnly = false)
        {
            var bookmark = await _viewModel.CreateBookmarkFromActiveDocumentAsync(showErrors: false);
            if (bookmark == null) return;

            var link = !fileOnly && bookmark.EditorState?.HasSelection == true
                ? await DocumentLinkService.ResolveDroppedCodeAsync(
                    _viewModel, bookmark.EditorState.SelectedText, bookmark)
                : null;
            if (link == null)
            {
                var hasSymbol = !fileOnly && !string.IsNullOrWhiteSpace(bookmark.Symbol);
                link = new DocumentLink
                {
                    Kind = hasSymbol ? DocumentLinkKind.Symbol : DocumentLinkKind.File,
                    Target = hasSymbol ? bookmark.Symbol : bookmark.Path,
                    Caption = fileOnly ? System.IO.Path.GetFileName(bookmark.Path) : bookmark.Name,
                    Project = fileOnly ? string.Empty : bookmark.Project,
                    SourceId = bookmark.SourceId
                };
            }
            if (string.IsNullOrWhiteSpace(link.Target)) return;

            var caption = System.Net.WebUtility.HtmlEncode(
                string.IsNullOrWhiteSpace(link.Caption) ? link.Target : link.Caption);
            var href = System.Net.WebUtility.HtmlEncode(HtmlWebEditorCommentControl.GetEditorLinkHref(link));
            var data = new DataObject();
            data.SetData(DataFormats.UnicodeText, DocumentLinkService.ToMarkdown(link));
            data.SetData(DataFormats.Html,
                HtmlWebEditorCommentControl.BuildClipboardHtml(
                    "<a data-docsets-copy-link=\"1\" href=\"" + href + "\">" + caption + "</a>"));
            Clipboard.SetDataObject(data, true);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ApplyDpiMetrics();
            RestoreSplitterPosition();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SaveLocalSettings();
                _viewModel.TreeChanged -= ViewModel_TreeChanged;
                _viewModel.UndoRedoStateRestored -= ViewModel_UndoRedoStateRestored;
                _propertiesSaveTimer.Stop();
                _propertiesSaveTimer.Dispose();
                _experimentalPropertiesSaveTimer.Stop();
                _experimentalPropertiesSaveTimer.Dispose();
                _disposingProperties = true;
                CancelPreview(ref _previewCancellation);
                CancelPreview(ref _experimentalPreviewCancellation);
                _consolasFont.Dispose();

                foreach (var font in boldFonts.Values)
                {
                    font.Dispose();
                }

                boldFonts.Clear();
            }

            base.Dispose(disposing);
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, ColumnCount = 1 };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(root);

            var documentRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = false,
                Padding = new Padding(3, 3, 3, 0)
            };
            _openDocSetButton.Text = "Открыть…";
            _openDocSetButton.AutoSize = true;
            _createDocSetButton.Text = "Создать…";
            _createDocSetButton.AutoSize = true;
            documentRow.Controls.Add(_openDocSetButton);
            documentRow.Controls.Add(_createDocSetButton);
            root.Controls.Add(documentRow, 0, 0);

            var top = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Padding = new Padding(3) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var workspaceLabel = new Label { Text = "Workspace:", AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 4, 0) };
            top.Controls.Add(workspaceLabel, 0, 0);
            _workspaceCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _workspaceCombo.Width = DpiService.Scale(this, 140);
            _workspaceCombo.Anchor = AnchorStyles.Left;
            top.Controls.Add(_workspaceCombo, 1, 0);
            root.Controls.Add(top, 0, 1);

            _toolStrip.GripStyle = ToolStripGripStyle.Hidden;
            _toolStrip.LayoutStyle = ToolStripLayoutStyle.Flow;
            _toolStrip.Dock = DockStyle.Fill;
            _toolStrip.AutoSize = true;
            _toolStrip.CanOverflow = false;
            ((FlowLayoutSettings)_toolStrip.LayoutSettings).WrapContents = true;
            _toolStrip.ImageScalingSize = new Size(DpiIconSize, DpiIconSize);
            SetupUndoRedoButtons();
            _toolStrip.Items.Add(new ToolStripSeparator());
            //AddButton("+Группа", _viewModel.AddSetCommand);
            //AddButton("Переим.", _viewModel.RenameSetCommand);
            //AddButton("-Группа", _viewModel.DeleteSetCommand);
            //_toolStrip.Items.Add(new ToolStripSeparator());
            //AddButton("+Папка", _viewModel.AddRootFolderCommand);
            //AddButton("+Вложенная", _viewModel.AddChildFolderCommand);
            AddButton("+Закладка", _viewModel.AddBookmarkCommand, AppIcon.LinkSymbol, "Добавить закладку (Ctrl+Num+)");
            _toolStrip.Items.Add(new ToolStripSeparator());
            AddTreeNavigationButtons();
            _toolStrip.Items.Add(new ToolStripSeparator());
            AddFindButtons();
            _toolStrip.Items.Add(new ToolStripSeparator());
            AddTreeActivationModeButtons();
            _toolStrip.Items.Add(new ToolStripSeparator());
            AddPropertiesPanelButton();
            AddPanelsButton();
            _toolStrip.Items.Add(new ToolStripSeparator());
            //AddButton("Копировать", _viewModel.CopySelectedNodesCommand);
            //AddButton("Вставить", _viewModel.PasteNodesCommand);
            top.Controls.Add(_toolStrip, 2, 0);

            var groupsPanel = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, RowCount = 2, ColumnCount = 1, Margin = Padding.Empty, Padding = Padding.Empty };
            groupsPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            groupsPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            groupsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            ConfigureGroupsStrip(_standardGroupsStrip, canOverflow: false);
            ConfigureGroupsStrip(_groupsStrip, canOverflow: true);
            _groupsStrip.MouseUp += GroupsStrip_MouseUp;
            _groupsStrip.KeyDown += GroupsStrip_KeyDown;
            groupsPanel.Controls.Add(_standardGroupsStrip, 0, 0);
            groupsPanel.Controls.Add(_groupsStrip, 0, 1);
            root.Controls.Add(groupsPanel, 0, 3);
            root.Controls.Add(CreateFilterRow(), 0, 2);

            _contentSplit.Dock = DockStyle.Fill;
            _contentSplit.Orientation = Orientation.Horizontal;
            _contentSplit.FixedPanel = FixedPanel.Panel2;
            _contentSplit.Panel1MinSize = 0;
            _contentSplit.Panel2MinSize = 0;
            _contentSplit.SplitterWidth = 5;
            _contentSplit.Panel1.Controls.Add(_tree);

            var propertiesHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(3) };
            _propertiesTabs.Dock = DockStyle.Fill;
            var classicPropertiesTab = new TabPage("Свойства-1");
            var experimentalPropertiesTab = new TabPage("Свойства-2");
            classicPropertiesTab.Controls.Add(_propertiesPanel);
            // experimentalPropertiesTab.Controls.Add(_experimentalPropertiesPanel);
            // _propertiesTabs.TabPages.Add(classicPropertiesTab);
            // _propertiesTabs.TabPages.Add(experimentalPropertiesTab);
            // propertiesHost.Controls.Add(_propertiesTabs);
            propertiesHost.Controls.Add(_experimentalPropertiesPanel);
            _contentSplit.Panel2.Controls.Add(propertiesHost);

            _statusLabel.Dock = DockStyle.Fill;
            _statusLabel.AutoEllipsis = true;
            _statusLabel.Padding = new Padding(4, 2, 4, 2);
            root.Controls.Add(_contentSplit, 0, 4);
            root.Controls.Add(_statusLabel, 0, 5);
        }

        private static void ConfigureGroupsStrip(ToolStrip strip, bool canOverflow)
        {
            strip.Dock = DockStyle.Fill;
            strip.GripStyle = ToolStripGripStyle.Hidden;
            strip.RenderMode = ToolStripRenderMode.System;
            strip.CanOverflow = canOverflow;
            strip.LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow;
            strip.Stretch = true;
            strip.AutoSize = true;
            strip.ShowItemToolTips = true;
            strip.Padding = new Padding(2, 1, 2, 1);
        }

        private Control CreateFilterRow()
        {
            var row = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = false,
                Padding = new Padding(4, 2, 4, 2)
            };

            var resetButton = new Button
            {
                Text = "X",
                AutoSize = false,
                Width = 26,
                Height = 24,
                Margin = new Padding(0, 0, 5, 0),
                FlatStyle = FlatStyle.System
            };
            resetButton.Click += (_, __) => ResetFilters();
            new ToolTip().SetToolTip(resetButton, "Сбросить текстовый и цветовой фильтры");
            row.Controls.Add(resetButton);

            row.Controls.Add(new Label { Text = "Фильтр:", AutoSize = true, Padding = new Padding(0, 5, 4, 0) });
            _filterTextBox.Width = 220;
            _filterTextBox.TextChanged += (_, __) => { RebuildTree(); SaveLocalState(); };
            row.Controls.Add(_filterTextBox);

            var colorStrip = new ToolStrip
            {
                GripStyle = ToolStripGripStyle.Hidden,
                AutoSize = true,
                CanOverflow = false,
                RenderMode = ToolStripRenderMode.System,
                Padding = new Padding(0),
                Margin = new Padding(5, 0, 0, 0)
            };

            _filterColorsButton.Text = "Цвета: без фильтра";
            _filterColorsButton.DisplayStyle = ToolStripItemDisplayStyle.Text;
            colorStrip.Items.Add(_filterColorsButton);
            BuildFilterColorMenu();
            row.Controls.Add(colorStrip);
            var tagStrip = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, AutoSize = true, CanOverflow = false, RenderMode = ToolStripRenderMode.System, Padding = new Padding(0), Margin = new Padding(5, 0, 0, 0) };
            _filterTagsButton.DisplayStyle = ToolStripItemDisplayStyle.Text;
            _filterTagsButton.DropDownOpening += (_, __) => BuildFilterTagMenu();
            tagStrip.Items.Add(_filterTagsButton);
            row.Controls.Add(tagStrip);

            _selectedFilterColorsPanel.AutoSize = true;
            _selectedFilterColorsPanel.WrapContents = false;
            _selectedFilterColorsPanel.Margin = new Padding(5, 2, 0, 0);
            _selectedFilterColorsPanel.Padding = new Padding(0);
            row.Controls.Add(_selectedFilterColorsPanel);

            _recentCurrentSolutionOnly.Text = "Текущий solution";
            _recentCurrentSolutionOnly.AutoSize = true;
            _recentCurrentSolutionOnly.Margin = new Padding(10, 4, 0, 0);
            _recentCurrentSolutionOnly.Visible = false;
            _recentCurrentSolutionOnly.CheckedChanged += (_, __) =>
            {
                if (_refreshing) return;
                RebuildTree();
                SaveLocalState();
            };
            row.Controls.Add(_recentCurrentSolutionOnly);

            UpdateFilterColorUi();
            return row;
        }

        private void BuildFilterColorMenu()
        {
            _filterColorsButton.DropDownItems.Clear();
            _filterColorMenuItems.Clear();

            _noColorFilterMenuItem = new ToolStripMenuItem("Без фильтра");
            _noColorFilterMenuItem.Click += (_, __) => ClearColorFilter();
            _filterColorsButton.DropDownItems.Add(_noColorFilterMenuItem);
            _filterColorsButton.DropDownItems.Add(new ToolStripSeparator());
            foreach (var definition in BookmarkColorService.All)
                AddFilterColorMenuItem(definition.Name, definition.Value);
        }

        private void AddFilterColorMenuItem(string text, BookmarkColor color)
        {
            var item = new ToolStripMenuItem(text)
            {
                ImageScaling = ToolStripItemImageScaling.None,
                Tag = color
            };
            item.Click += (_, __) => ToggleColorFilter(color);
            _filterColorMenuItems[color] = item;
            _filterColorsButton.DropDownItems.Add(item);
        }

        private void ToggleColorFilter(BookmarkColor color)
        {
            if (_filterColors.Contains(color))
                _filterColors.Remove(color);
            else
                _filterColors.Add(color);

            UpdateFilterColorUi();
            RebuildTree();
            SaveLocalState();
        }

        private void ClearColorFilter()
        {
            _updatingColorFilter = true;
            try
            {
                _filterColors.Clear();
            }
            finally
            {
                _updatingColorFilter = false;
            }

            UpdateFilterColorUi();
            RebuildTree();
            SaveLocalState();
        }

        private void ResetFilters()
        {
            _updatingColorFilter = true;
            try
            {
                _filterColors.Clear();
                _filterTagIds.Clear();
                _filterTagsButton.Text = "Теги: без фильтра";
                _filterTextBox.Text = string.Empty;
            }
            finally
            {
                _updatingColorFilter = false;
            }

            UpdateFilterColorUi();
            RebuildTree();
            SaveLocalState();
        }

        private void UpdateFilterColorUi()
        {
            var hasFilter = _filterColors.Count > 0;
            if (_noColorFilterMenuItem != null)
            {
                SetFilterMenuImage(_noColorFilterMenuItem, CreateFilterChoiceImage(null, !hasFilter));
            }

            foreach (var pair in _filterColorMenuItems)
            {
                SetFilterMenuImage(pair.Value, CreateFilterChoiceImage(pair.Key, _filterColors.Contains(pair.Key)));
            }

            _filterColorsButton.Text = hasFilter
                ? "Цвета: " + _filterColors.Count
                : "Цвета: без фильтра";

            _selectedFilterColorsPanel.SuspendLayout();
            try
            {
                _selectedFilterColorsPanel.Controls.Clear();
                foreach (var color in _filterColors.OrderBy(x => (int)x))
                {
                    var marker = new Label
                    {
                        AutoSize = false,
                        Width = DpiIconSize,
                        Height = DpiIconSize,
                        Margin = new Padding(2, 0, 0, 0),
                        BackColor = BookmarkColorService.GetColor(color),
                        BorderStyle = BorderStyle.FixedSingle,
                        Text = color == BookmarkColor.None ? "×" : string.Empty,
                        TextAlign = ContentAlignment.MiddleCenter
                    };
                    new ToolTip().SetToolTip(marker, GetBookmarkColorName(color));
                    _selectedFilterColorsPanel.Controls.Add(marker);
                }
            }
            finally
            {
                _selectedFilterColorsPanel.ResumeLayout();
            }
        }

        private Image CreateFilterChoiceImage(BookmarkColor? color, bool selected)
        {
            var bitmap = new Bitmap(DpiService.Scale(this, 36), DpiService.Scale(this, 16));
            bitmap.SetResolution(DeviceDpi, DeviceDpi);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Transparent);
                DrawFilterCheckBox(graphics, selected);
                if (color.HasValue)
                {
                    var swatch = new Rectangle(DpiService.Scale(this, 20), DpiService.Scale(this, 1), DpiService.Scale(this, 13), DpiService.Scale(this, 13));
                    using (var brush = new SolidBrush(GetBookmarkColor(color.Value))) graphics.FillRectangle(brush, swatch);
                    graphics.DrawRectangle(Pens.Black, swatch);
                    if (color.Value == BookmarkColor.None) graphics.DrawLine(Pens.Gray, swatch.Left, swatch.Bottom, swatch.Right, swatch.Top);
                }
            }
            return bitmap;
        }

        private void DrawFilterCheckBox(Graphics graphics, bool selected)
        {
            var checkBox = new Rectangle(0, DpiService.Scale(this, 1), DpiService.Scale(this, 13), DpiService.Scale(this, 13));
            graphics.FillRectangle(SystemBrushes.Window, checkBox);
            graphics.DrawRectangle(SystemPens.ControlDarkDark, checkBox);
            if (!selected) return;
            using (var pen = new Pen(SystemColors.Highlight, DpiService.Scale(this, 2f)))
            {
                graphics.DrawLines(pen, new[]
                {
                    new Point(DpiService.Scale(this, 3), DpiService.Scale(this, 7)),
                    new Point(DpiService.Scale(this, 6), DpiService.Scale(this, 10)),
                    new Point(DpiService.Scale(this, 11), DpiService.Scale(this, 3))
                });
            }
        }
        private static void SetFilterMenuImage(ToolStripMenuItem item, Image image)
        {
            var oldImage = item.Image;
            item.Image = image;
            item.ImageScaling = ToolStripItemImageScaling.None;
            oldImage?.Dispose();
        }

        private static string GetBookmarkColorName(BookmarkColor color) => BookmarkColorService.GetName(color);

        private bool MatchesFilter(DocumentItem item)
        {
            if (item == null)
                return false;

            var resolved = _viewModel.ResolvePin(item) ?? item;
            if (!_showSetsOverview && _recentCurrentSolutionOnly.Checked && ReferenceEquals(_viewModel.SelectedSet, _viewModel.RecentRoot) &&
                !string.Equals(resolved.ModifiedInSolution, _viewModel.CurrentSolutionName, StringComparison.OrdinalIgnoreCase))
                return false;
            var text = (_filterTextBox.Text ?? string.Empty).Trim();
            var displayName = item.IsRecentItem ? item.Name : resolved.Name;
            if (text.Length > 0 &&
                (displayName ?? string.Empty).IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0 &&
                (resolved.ModifiedInSolution ?? string.Empty).IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0)
                return false;

            return (_filterColors.Count == 0 || _filterColors.Contains(resolved.Color)) &&
                   (_filterTagIds.Count == 0 || resolved.TagIds.Any(id => _filterTagIds.Contains(id)));
        }

        private static IEnumerable<ColumnSpec> GetDefaultColumnSpecs()
        {
            yield return new ColumnSpec("name", "Название", 340);
            yield return new ColumnSpec("comment", "Заметка", 240);
            yield return new ColumnSpec("tags", "Теги", 160);
            yield return new ColumnSpec("project", "Проект", 160);
            yield return new ColumnSpec("file", "Файл", 280);
            yield return new ColumnSpec("line", "Строка", 70);
            yield return new ColumnSpec("symbol", "Символ", 260);
            yield return new ColumnSpec("solution", "Solution", 150, false);
            yield return new ColumnSpec("modified", BookmarkDateFields.ModifiedCaption, 145, false);
            yield return new ColumnSpec("created", BookmarkDateFields.CreatedCaption, 145, false);
            yield return new ColumnSpec("lastOpened", BookmarkDateFields.LastOpenedCaption, 165, false);
        }

        private void BuildColumns(TreeViewAdv tree, Dictionary<string, TreeColumn> columns)
        {
            foreach (TreeColumn column in tree.Columns) _columnKeys.Remove(column);
            columns.Clear();
            tree.Columns.Clear();

            var specs = GetDefaultColumnSpecs().ToList();
            var layout = _viewModel.Ui?.Columns ?? new List<ColumnLayout>();
            var layoutByKey = layout.ToDictionary(x => x.Key ?? string.Empty, StringComparer.OrdinalIgnoreCase);

            var orderedSpecs = specs
                .Select((spec, defaultOrder) => new
                {
                    Spec = spec,
                    Order = layoutByKey.TryGetValue(spec.Key, out var saved) ? saved.Order : defaultOrder
                })
                .OrderBy(x => x.Order)
                .Select(x => x.Spec)
                .ToList();

            _suppressColumnSave = true;
            try
            {
                foreach (var spec in orderedSpecs)
                {
                    layoutByKey.TryGetValue(spec.Key, out var saved);
                    var savedWidth = saved?.Width > 0 ? DpiService.ScaleBetween(saved.Width, layoutDpiAtLoad, DeviceDpi) : DpiService.Scale(this, spec.DefaultWidth);
                    var column = new TreeColumn(spec.Header, savedWidth)
                    {
                        IsVisible = saved?.IsVisible ?? spec.DefaultVisible
                    };

                    tree.Columns.Add(column);
                    columns[spec.Key] = column;
                    _columnKeys[column] = spec.Key;
                }
            }
            finally
            {
                _suppressColumnSave = false;
            }

            if (ReferenceEquals(tree, _tree)) SaveColumnLayout();
        }

        private void SaveColumnLayout()
        {
            if (_suppressColumnSave || _viewModel.Ui == null)
            {
                return;
            }

            var layouts = new List<ColumnLayout>();
            for (var i = 0; i < _tree.Columns.Count; i++)
            {
                var column = _tree.Columns[i];
                if (!_columnKeys.TryGetValue(column, out var key))
                {
                    continue;
                }

                layouts.Add(new ColumnLayout
                {
                    Key = key,
                    Order = i,
                    Width = column.Width,
                    IsVisible = column.IsVisible
                });
            }

            _viewModel.Ui.Columns = layouts;
            _viewModel.Ui.LayoutDpi = DeviceDpi;
            SaveLocalState();
        }

        private void RestoreSplitterPosition()
        {
            if (_viewModel.Ui == null || _contentSplit.ClientSize.Height <= 1)
            {
                return;
            }

            var restoredPanelHeight = DpiService.ScaleBetween(_viewModel.Ui.PropertiesPanelHeight, layoutDpiAtLoad, DeviceDpi);
            var panelHeight = Math.Max(_contentSplit.Panel2MinSize, restoredPanelHeight);
            var maximumPanelHeight = _contentSplit.ClientSize.Height
                - _contentSplit.Panel1MinSize
                - _contentSplit.SplitterWidth;
            panelHeight = Math.Min(panelHeight, Math.Max(_contentSplit.Panel2MinSize, maximumPanelHeight));

            _restoringSplitter = true;
            try
            {
                _contentSplit.SplitterDistance = Math.Max(_contentSplit.ClientSize.Height
                    - panelHeight
                    - _contentSplit.SplitterWidth, 1);
            }
            finally
            {
                _restoringSplitter = false;
            }
            _viewModel.Ui.PropertiesPanelHeight = panelHeight;
            _viewModel.Ui.LayoutDpi = DeviceDpi;
            layoutDpiAtLoad = DeviceDpi;
            SaveLocalState();
        }

        private void SaveSplitterPosition()
        {
            if (_restoringSplitter || _viewModel.Ui == null || _contentSplit.Panel2Collapsed)
            {
                return;
            }

            var panelHeight = _contentSplit.ClientSize.Height
                - _contentSplit.SplitterDistance
                - _contentSplit.SplitterWidth;
            if (panelHeight < _contentSplit.Panel2MinSize)
            {
                return;
            }

            if (_viewModel.Ui.PropertiesPanelHeight != panelHeight)
            {
                _viewModel.Ui.PropertiesPanelHeight = panelHeight;
                _viewModel.Ui.LayoutDpi = DeviceDpi;
                layoutDpiAtLoad = DeviceDpi;
                SaveLocalState();
            }
        }

        private void ShowHeaderMenu(TreeViewAdv tree, Point location)
        {
            _headerMenu.Items.Clear();
            var clickedColumn = GetColumnAt(tree, location);

            foreach (var spec in GetDefaultColumnSpecs())
            {
                var column = tree.Columns.Cast<TreeColumn>().FirstOrDefault(candidate =>
                    _columnKeys.TryGetValue(candidate, out var key) && key == spec.Key);
                if (column == null)
                {
                    continue;
                }

                var item = new ToolStripMenuItem(spec.Header)
                {
                    Checked = column.IsVisible,
                    CheckOnClick = true,
                    Tag = column
                };

                item.CheckedChanged += (_, __) =>
                {
                    var menuItem = (ToolStripMenuItem)_;
                    var c = (TreeColumn)menuItem.Tag;
                    if (!menuItem.Checked && tree.Columns.Cast<TreeColumn>().Count(x => x.IsVisible) <= 1)
                    {
                        menuItem.Checked = true;
                        return;
                    }

                    c.IsVisible = menuItem.Checked;
                    tree.Update();
                    if (ReferenceEquals(tree, _tree)) SaveColumnLayout();
                };

                _headerMenu.Items.Add(item);
            }

            _headerMenu.Items.Add(new ToolStripSeparator());

            var showAll = new ToolStripMenuItem("Показать все колонки");
            showAll.Click += (_, __) =>
            {
                foreach (TreeColumn column in tree.Columns)
                {
                    column.IsVisible = true;
                }

                tree.Update();
                if (ReferenceEquals(tree, _tree)) SaveColumnLayout();
            };
            _headerMenu.Items.Add(showAll);

            var autoWidth = new ToolStripMenuItem("Автоширина видимых колонок");
            autoWidth.Click += (_, __) =>
            {
                AutoSizeVisibleColumns(tree);
                if (ReferenceEquals(tree, _tree)) SaveColumnLayout();
            };
            _headerMenu.Items.Add(autoWidth);

            if (clickedColumn != null)
            {
                _headerMenu.Items.Add(new ToolStripSeparator());

                var left = new ToolStripMenuItem("Сдвинуть колонку влево");
                left.Enabled = tree.Columns.IndexOf(clickedColumn) > 0;
                left.Click += (_, __) => MoveColumn(tree, clickedColumn, -1);
                _headerMenu.Items.Add(left);

                var right = new ToolStripMenuItem("Сдвинуть колонку вправо");
                right.Enabled = tree.Columns.IndexOf(clickedColumn) >= 0 && tree.Columns.IndexOf(clickedColumn) < tree.Columns.Count - 1;
                right.Click += (_, __) => MoveColumn(tree, clickedColumn, 1);
                _headerMenu.Items.Add(right);
            }

            _headerMenu.Show(tree, location);
        }


        private TreeColumn GetColumnAt(TreeViewAdv tree, Point location)
        {
            if (location.Y > tree.ColumnHeaderHeight)
            {
                return null;
            }

            var x = -tree.OffsetX;
            foreach (TreeColumn column in tree.Columns)
            {
                if (!column.IsVisible)
                {
                    continue;
                }

                var rect = new Rectangle(x, 0, column.Width, tree.ColumnHeaderHeight);
                if (rect.Contains(location))
                {
                    return column;
                }

                x += column.Width;
            }

            return null;
        }

        private void MoveColumn(TreeViewAdv tree, TreeColumn column, int delta)
        {
            var index = tree.Columns.IndexOf(column);
            var newIndex = index + delta;
            if (index < 0 || newIndex < 0 || newIndex >= tree.Columns.Count)
            {
                return;
            }

            _suppressColumnSave = true;
            try
            {
                tree.Columns.Remove(column);
                tree.Columns.Insert(newIndex, column);
            }
            finally
            {
                _suppressColumnSave = false;
            }

            tree.Update();
            if (ReferenceEquals(tree, _tree)) SaveColumnLayout();
        }

        private void AutoSizeVisibleColumns(TreeViewAdv tree = null)
        {
            tree = tree ?? _tree;
            foreach (TreeColumn column in tree.Columns)
            {
                if (!column.IsVisible || !_columnKeys.TryGetValue(column, out var key))
                {
                    continue;
                }

                var headerWidth = TextRenderer.MeasureText(column.Header, tree.Font).Width + DpiService.Scale(this, 24);
                var valueWidth = EnumerateItems(ReferenceEquals(tree, _pinTree)
                        ? _viewModel.PinRoot?.Children : _viewModel.CurrentNodes)
                    .Select(x => GetColumnText(x, key))
                    .Where(x => !string.IsNullOrEmpty(x))
                    .Select(x => TextRenderer.MeasureText(x, tree.Font).Width + DpiService.Scale(this, 24))
                    .DefaultIfEmpty(0)
                    .Max();

                column.Width = Math.Min(Math.Max(headerWidth, valueWidth), 700);
            }

            tree.Update();
        }

        private static IEnumerable<DocumentItem> EnumerateItems(IEnumerable<DocumentItem> items)
        {
            if (items == null)
            {
                yield break;
            }

            foreach (var item in items)
            {
                yield return item;
                foreach (var child in EnumerateItems(item.Children))
                {
                    yield return child;
                }
            }
        }

        private Image GetTagImage(DocumentItem item)
        {
            if (item?.TagIds == null || item.TagIds.Count == 0) return null;
            var icons = item.TagIds.Select(id => _viewModel.Tags.FirstOrDefault(x => string.Equals(x?.Id, id, StringComparison.OrdinalIgnoreCase))?.Icon ?? "");
            return TagIconProvider.GetStrip(icons, DpiIconSize, 4);
        }
        private string GetTagText(DocumentItem item)
        {
            if (item?.TagIds == null || item.TagIds.Count == 0) return string.Empty;
            var names = item.TagIds.Select(id => _viewModel.Tags.FirstOrDefault(x => string.Equals(x?.Id, id, StringComparison.OrdinalIgnoreCase))?.Name ?? id);
            return string.Join(", ", names);
        }
        private string GetColumnText(DocumentItem item, string key)
        {
            var target = _viewModel.ResolvePin(item) ?? item;
            switch (key)
            {
                case "name":
                {
                    if (target == null) return item?.IsPinItem == true ? "<missing>" : string.Empty;
                    if (item?.IsRecentItem == true) return item.Name ?? string.Empty;
                    return target.NodeType == NodeType.Folder && string.IsNullOrWhiteSpace(target.Name) ? "Новая папка" : target.Name ?? string.Empty;
                }
                case "file": return target?.Path ?? string.Empty;
                case "line": return target == null || target.NodeType == NodeType.Folder ? string.Empty : target.Line.ToString();
                case "comment": return target?.ContentFirstLine ?? string.Empty;
                case "tags": return GetTagText(target);
                case "project": return target?.Project ?? string.Empty;
                case "symbol": return target?.Symbol ?? string.Empty;
                case "solution": return target?.ModifiedInSolution ?? string.Empty;
                case "modified": return BookmarkDateFields.Format(target?.ModifiedAtUtc);
                case "created": return BookmarkDateFields.Format(target?.CreatedAtUtc);
                case "lastOpened": return BookmarkDateFields.Format(target?.LastOpenedAtUtc);
                default: return string.Empty;
            }
        }

        private void AddButton(string text, WpfCommand command, AppIcon? icon = null, string toolTipText = null)
        {
            var button = new ToolStripButton(text)
            {
                DisplayStyle = icon.HasValue ? ToolStripItemDisplayStyle.ImageAndText : ToolStripItemDisplayStyle.Text,
                Image = icon.HasValue ? IconProvider.Get(icon.Value, DpiIconSize) : null,
                ToolTipText = toolTipText ?? text
            };
            button.Click += (_, __) => Execute(command, null);
            _toolStrip.Items.Add(button);
        }

        private void AddTreeNavigationButtons()
        {
            _expandAllButton.DisplayStyle = ToolStripItemDisplayStyle.Image;
            _expandAllButton.Image = IconProvider.Get(AppIcon.ExpandAll, DpiIconSize);
            _expandAllButton.ToolTipText = "Развернуть все узлы дерева";
            _expandAllButton.Click += (_, __) => _tree.ExpandAll();

            _collapseAllButton.DisplayStyle = ToolStripItemDisplayStyle.Image;
            _collapseAllButton.Image = IconProvider.Get(AppIcon.CollapseAll, DpiIconSize);
            _collapseAllButton.ToolTipText = "Свернуть все узлы дерева";
            _collapseAllButton.Click += (_, __) => _tree.CollapseAll();

            _previousTreeNodeButton.DisplayStyle = ToolStripItemDisplayStyle.Image;
            _previousTreeNodeButton.Image = IconProvider.Get(AppIcon.NavigatePrevious, DpiIconSize);
            _previousTreeNodeButton.ToolTipText = "Перейти к предыдущей видимой закладке";
            _previousTreeNodeButton.Click += (_, __) => MoveTreeBookmark(-1);

            _nextTreeNodeButton.DisplayStyle = ToolStripItemDisplayStyle.Image;
            _nextTreeNodeButton.Image = IconProvider.Get(AppIcon.NavigateNext, DpiIconSize);
            _nextTreeNodeButton.ToolTipText = "Перейти к следующей видимой закладке";
            _nextTreeNodeButton.Click += (_, __) => MoveTreeBookmark(1);

            _toolStrip.Items.Add(_expandAllButton);
            _toolStrip.Items.Add(_collapseAllButton);
            _toolStrip.Items.Add(_previousTreeNodeButton);
            _toolStrip.Items.Add(_nextTreeNodeButton);
        }

        private void MoveTreeBookmark(int delta)
        {
            var nodes = EnumerateTreeNodes(_tree.Root)
                .Where(node => (node.Tag as BookmarkTreeNode)?.Item?.Type != BookmarkType.Empty)
                .ToList();

            if (nodes.Count == 0)
            {
                return;
            }

            var current = _tree.CurrentNode ?? _tree.SelectedNode;
            var index = nodes.IndexOf(current);
            if (index < 0)
            {
                index = delta > 0 ? -1 : 0;
            }

            index = (index + delta) % nodes.Count;
            if (index < 0)
            {
                index += nodes.Count;
            }

            var targetNode = nodes[index];
            var item = (targetNode.Tag as BookmarkTreeNode)?.Item;
            if (item == null)
            {
                return;
            }

            _tree.ClearSelection();
            targetNode.IsSelected = true;
            _tree.SelectedNode = targetNode;
            _tree.EnsureVisible(targetNode);
            _viewModel.SetSelectedNodes(new[] { item });
            LoadPropertiesPanel(item);
            Execute(_viewModel.OpenBookmarkCommand, item);
        }
        
        private IEnumerable<TreeNodeAdv> EnumerateVisibleTreeNodes(TreeNodeAdv root)
        {
            foreach (TreeNodeAdv child in root.Children)
            {
                yield return child;
                if (!child.IsExpanded)
                {
                    continue;
                }

                foreach (var nested in EnumerateVisibleTreeNodes(child))
                {
                    yield return nested;
                }
            }
        }

        private void AddTreeActivationModeButtons()
        {
            return;
            _toolStrip.Items.Add(new ToolStripLabel("Клик:"));

            SetupActivationModeButton(
                _classicActivationButton,
                "Classic",
                "Старое поведение: одинарный клик выбирает, двойной клик открывает закладку",
                TreeActivationMode.ClassicDoubleClickOpen);

            SetupActivationModeButton(
                _clickOpenActivationButton,
                "Click→Open",
                "Новое поведение: одинарный клик открывает закладку, двойной клик открывает свойства",
                TreeActivationMode.ClickOpenDoubleClickProperties);

            _toolStrip.Items.Add(_classicActivationButton);
            _toolStrip.Items.Add(_clickOpenActivationButton);
            UpdateActivationModeButtons();
        }

        private void SetupActivationModeButton(ToolStripButton button, string text, string tooltip, TreeActivationMode mode)
        {
            button.Text = text;
            button.ToolTipText = tooltip;
            button.DisplayStyle = ToolStripItemDisplayStyle.Text;
            button.CheckOnClick = false;
            button.Tag = mode;
            button.Click += (_, __) => SetTreeActivationMode(mode);
        }

        private void UpdateActivationModeButtons()
        {
            _classicActivationButton.Checked = _treeActivationMode == TreeActivationMode.ClassicDoubleClickOpen;
            _clickOpenActivationButton.Checked = _treeActivationMode == TreeActivationMode.ClickOpenDoubleClickProperties;
        }

        private void SetupUndoRedoButtons()
        {
            _undoButton.DisplayStyle = ToolStripItemDisplayStyle.Image;
            _undoButton.Image = IconProvider.Get(AppIcon.Undo, DpiIconSize);
            _undoButton.ImageScaling = ToolStripItemImageScaling.None;
            _undoButton.ToolTipText = "Отменить (Ctrl+Z)";
            _undoButton.ButtonClick += async (_, __) => await _viewModel.UndoManyAsync(1);
            _undoButton.DropDownOpening += (_, __) => FillUndoDropDown(_undoButton, _viewModel.UndoOperations, true);

            _redoButton.DisplayStyle = ToolStripItemDisplayStyle.Image;
            _redoButton.Image = IconProvider.Get(AppIcon.Redo, DpiIconSize);
            _redoButton.ImageScaling = ToolStripItemImageScaling.None;
            _redoButton.ToolTipText = "Повторить (Ctrl+Y)";
            _redoButton.ButtonClick += async (_, __) => await _viewModel.RedoManyAsync(1);
            _redoButton.DropDownOpening += (_, __) => FillUndoDropDown(_redoButton, _viewModel.RedoOperations, false);

            _toolStrip.Items.Add(_undoButton);
            _toolStrip.Items.Add(_redoButton);
        }

        private void FillUndoDropDown(ToolStripSplitButton button, IReadOnlyList<string> operations, bool undo)
        {
            button.DropDownItems.Clear();
            if (operations.Count == 0)
            {
                button.DropDownItems.Add(new ToolStripMenuItem("Нет операций") { Enabled = false });
                return;
            }

            for (var i = 0; i < operations.Count; i++)
            {
                var count = i + 1;
                var item = new ToolStripMenuItem(operations[i]);
                item.ToolTipText = undo ? $"Отменить операций: {count}" : $"Повторить операций: {count}";
                item.Click += async (_, __) =>
                {
                    if (undo) await _viewModel.UndoManyAsync(count);
                    else await _viewModel.RedoManyAsync(count);
                };
                button.DropDownItems.Add(item);
            }
        }

        private void AddFindButtons()
        {
            _findPreviousButton.DisplayStyle = ToolStripItemDisplayStyle.Image;
            _findPreviousButton.ToolTipText = "Предыдущий результат поиска";
            _findPreviousButton.Click += (_, __) => MoveFindSelection(-1);

            _searchTextBox.AutoSize = false;
            _searchTextBox.Width = DpiService.Scale(this, 120);
            _searchTextBox.ToolTipText = "Поиск по закладкам и комментариям";
            _searchTextBox.TextChanged += (_, __) => RunTextSearch(_searchTextBox.Text, showPopup: true);
            _searchTextBox.TextBox.AllowDrop = true;
            _searchTextBox.TextBox.DragEnter += SearchTextBoxDragEnter;
            _searchTextBox.TextBox.DragOver += SearchTextBoxDragEnter;
            _searchTextBox.TextBox.DragDrop += SearchTextBoxDragDrop;
            _searchTextBox.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter) { MoveFindSelection(e.Shift ? -1 : 1); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Escape) _searchDropDown.Close();
            };

            _findButton.DisplayStyle = ToolStripItemDisplayStyle.Text;
            _findButton.Text = "▼";
            _findButton.ToolTipText = "Показать результаты; двойной клик — найти активный символ редактора";
            _findButton.Click += (_, __) => ShowSearchPopup(focusResults: true);
            _findButton.DoubleClickEnabled = true;
            _findButton.DoubleClick += async (_, __) => await FindBookmarksInCurrentSetAsync();

            _findCounterLabel.AutoSize = true;
            _findCounterLabel.ToolTipText = "Текущий результат: всего найдено";

            _findNextButton.DisplayStyle = ToolStripItemDisplayStyle.Image;
            _findNextButton.ToolTipText = "Следующий результат поиска";
            _findNextButton.Click += (_, __) => MoveFindSelection(1);

            _popupSearchResults.ResultActivated += (index, result) => { _findIndex = index; SelectFindResult(); UpdateSearchSelection(ensureVisible: false); _searchDropDown.Close(); };
            _popupSearchResults.ShowAllRequested += (_, __) => ShowAllSearchResults();
            _searchPanel.Results.ResultActivated += (index, result) => { _findIndex = index; SelectFindResult(); UpdateSearchSelection(ensureVisible: false); };
            _searchPanel.Results.ColumnLayoutChanged += (_, __) => SaveLocalState();
            _searchPanel.Results.SortChanged += (_, __) =>
            {
                ApplyFindSorting();
                SaveLocalState();
            };
            _searchPanel.PreviousRequested += (_, __) => MoveFindSelection(-1);
            _searchPanel.NextRequested += (_, __) => MoveFindSelection(1);            _searchPanel.SearchChanged += (_, __) =>
            {
                if (_syncingSearchUi) return;
                _syncingSearchUi = true;
                try { _searchTextBox.Text = _searchPanel.Query; }
                finally { _syncingSearchUi = false; }
                RunSearch(_searchPanel.CreateRequest(), showPopup: false);
            };

            var host = new ToolStripControlHost(_popupSearchResults) { AutoSize = false, Size = DpiService.Scale(this, new Size(600, 320)), Margin = Padding.Empty, Padding = Padding.Empty };
            _popupSearchResults.Size = host.Size;
            _searchDropDown.Padding = Padding.Empty;
            _searchDropDown.Items.Add(host);

            _toolStrip.Items.Add(_findPreviousButton);
            _toolStrip.Items.Add(_searchTextBox);
            _toolStrip.Items.Add(_findButton);
            _toolStrip.Items.Add(_findNextButton);
            _toolStrip.Items.Add(_findCounterLabel);
            UpdateFindCounter();
        }

        internal TreeViewAdv CreatePinTree(TreeModel model)
        {
            _pinTree = new TreeViewAdv();
            BuildTree(_pinTree, model, new Dictionary<string, TreeColumn>(StringComparer.OrdinalIgnoreCase));
            WireBookmarkTreeEvents(_pinTree);
            return _pinTree;
        }

        internal void RefreshPinTree(TreeModel model, IEnumerable<DocumentItem> pins)
        {
            if (_pinTree == null || _pinTree.IsDisposed) return;
            var items = pins.ToArray();
            if (ReferenceEquals(_selectionTree, _pinTree))
            {
                var ids = new HashSet<string>(items.Select(pin => pin.Id), StringComparer.OrdinalIgnoreCase);
                var selected = _viewModel.SelectedNodes.Where(pin => ids.Contains(pin.Id)).ToArray();
                if (selected.Length != _viewModel.SelectedNodes.Count) _viewModel.SetSelectedNodes(selected);
            }
            var wasSelecting = _selectingFromFind;
            _selectingFromFind = true;
            _pinTree.BeginUpdate();
            try
            {
                model.Nodes.Clear();
                foreach (var pin in items)
                {
                    var node = BookmarkTreeNode.CreateFiltered(pin, MatchesFilter);
                    if (node != null) model.Nodes.Add(node);
                }
                ApplyPinTreeSelection(CurrentCommentItem);
            }
            finally
            {
                _pinTree.EndUpdate();
                _selectingFromFind = wasSelecting;
            }
        }

        internal void MirrorPinTreeSelection(DocumentItem item)
        {
            if (_pinTree == null || _pinTree.IsDisposed || ReferenceEquals(_selectionTree, _pinTree)) return;
            var wasSelecting = _selectingFromFind;
            _selectingFromFind = true;
            try { ApplyPinTreeSelection(item); }
            finally { _selectingFromFind = wasSelecting; }
        }

        private void ApplyPinTreeSelection(DocumentItem item)
        {
            var selected = new HashSet<DocumentItem>(_viewModel.SelectedNodes);
            var usePinSelection = ReferenceEquals(_selectionTree, _pinTree);
            _pinTree.ClearSelection();
            foreach (var node in _pinTree.Root.Children)
            {
                var pin = (node.Tag as BookmarkTreeNode)?.Item;
                if (pin == null || (usePinSelection ? !selected.Contains(pin) :
                    !ReferenceEquals(_viewModel.ResolvePin(pin), item))) continue;
                node.IsSelected = true;
            }
        }

        private void BuildTree(TreeViewAdv tree, TreeModel model, Dictionary<string, TreeColumn> columns)
        {
            tree.Font = new Font("Segoe UI", 10f);
            tree.AutoRowHeight = true;
            //tree.RowHeight = 22;
            tree.AutoHeaderHeight = true;

            tree.Dock = DockStyle.Fill;
            tree.Model = model;
            tree.UseColumns = true;
            tree.FullRowSelect = true;
            tree.FullRowSelectActiveColor = SystemColors.Highlight;
            tree.FullRowSelectInactiveColor = Color.FromArgb(255, 226, 120);

            tree.GridLineStyle = GridLineStyle.Horizontal;
            tree.SelectionMode = TreeSelectionMode.Multi;
            tree.HideSelection = false;
            tree.AllowDrop = true;
            tree.AllowColumnReorder = true;
            tree.HighlightDropPosition = true;
            tree.ShowNodeToolTips = true;
            tree.DefaultToolTipProvider = new BookmarkToolTipProvider();
            tree.DragDropMarkColor = Color.DodgerBlue;
            tree.DragDropMarkWidth = 2;
            tree.TopEdgeSensivity = 0.25f;
            tree.BottomEdgeSensivity = 0.25f;

            BuildColumns(tree, columns);

            tree.NodeControls.Add(new NodeStateIcon { LeftMargin = DpiService.Scale(this, 1) });
            tree.NodeControls.Add(new ExpandingIcon { LeftMargin = DpiService.Scale(this, 1) });
            tree.NodeControls.Add(new NodeIcon
            {
                DataPropertyName = nameof(BookmarkTreeNode.Image),
                ParentColumn = columns["name"],
                LeftMargin = DpiService.Scale(this, 2),
            });
            tree.NodeControls.Add(new NodeIcon
            {
                DataPropertyName = nameof(BookmarkTreeNode.PinnedImage),
                ParentColumn = columns["name"],
                LeftMargin = 2,
                ScaleMode = ImageScaleMode.Clip
            });

            var colorNode = new NodeTextBox
            {
                DataPropertyName = nameof(BookmarkTreeNode.ColorMarker),
                ParentColumn = columns["name"],
                LeftMargin = 3
            };
            colorNode.DrawText += ColorNode_DrawText;
            tree.NodeControls.Add(colorNode);

            var nameNode = new OverflowNodeTextBox
            {
                DataPropertyName = nameof(BookmarkTreeNode.Name),
                ParentColumn = columns["name"],
                EditEnabled = true,
                IncrementalSearchEnabled = true,
                LeftMargin = 3,
                ColumnTextResolver = GetColumnTextForOverflow
            };
            nameNode.DrawText += NameTextBox_DrawText;
            nameNode.LabelChanged += NameNode_LabelChanged;

            tree.NodeControls.Add(nameNode);
            if (ReferenceEquals(tree, _tree)) _nameNode = nameNode;
            tree.NodeControls.Add(new NodeTextBox { DataPropertyName = nameof(BookmarkTreeNode.File), ParentColumn = columns["file"] });
            tree.NodeControls.Add(new NodeTextBox { DataPropertyName = nameof(BookmarkTreeNode.Line), ParentColumn = columns["line"] });
            tree.NodeControls.Add(new NodeTextBox { DataPropertyName = nameof(BookmarkTreeNode.Content), ParentColumn = columns["comment"] });
            tree.NodeControls.Add(new NodeIcon { DataPropertyName = nameof(BookmarkTreeNode.TagImage), ParentColumn = columns["tags"], LeftMargin = DpiService.Scale(this, 4), ScaleMode = ImageScaleMode.Clip });
            tree.NodeControls.Add(new NodeTextBox { DataPropertyName = nameof(BookmarkTreeNode.Project), ParentColumn = columns["project"] });
            tree.NodeControls.Add(new NodeTextBox { DataPropertyName = nameof(BookmarkTreeNode.Symbol), ParentColumn = columns["symbol"] });
            tree.NodeControls.Add(new NodeTextBox { DataPropertyName = nameof(BookmarkTreeNode.Solution), ParentColumn = columns["solution"] });
            tree.NodeControls.Add(new NodeTextBox { DataPropertyName = nameof(BookmarkTreeNode.Modified), ParentColumn = columns["modified"] });
            tree.NodeControls.Add(new NodeTextBox { DataPropertyName = nameof(BookmarkTreeNode.Created), ParentColumn = columns["created"] });
            tree.NodeControls.Add(new NodeTextBox { DataPropertyName = nameof(BookmarkTreeNode.LastOpened), ParentColumn = columns["lastOpened"] });
        }
        private string GetColumnTextForOverflow(TreeColumn column, TreeNodeAdv node)
        {
            if (column == null || node == null || !_columnKeys.TryGetValue(column, out var key))
            {
                return string.Empty;
            }

            var item = (node.Tag as BookmarkTreeNode)?.Item;
            return GetColumnText(item, key);
        }

        private void BuildMenus()
        {
            _nodeMenu.ImageScalingSize = new Size(DpiIconSize, DpiIconSize);
            _groupMenu.ImageScalingSize = new Size(DpiIconSize, DpiIconSize);
            AddImportSessionMenus();
            AddNodeMenu("Open", _viewModel.OpenBookmarkCommand, null, AppIcon.LinkSymbol);
            AddNodeMenu("Pin / Unpin", _viewModel.TogglePinCommand, null, AppIcon.PinOverlay);
            var goToOriginalMenu = new ToolStripMenuItem("Перейти к оригиналу") { Name = "GoToPinOriginal" };
            goToOriginalMenu.Click += (_, __) => GoToPinOriginal(GetCurrentItem());
            _nodeMenu.Items.Add(goToOriginalMenu);
            AddSyncWithCurrentPositionMenu();
            //AddMenu("Обновить", _viewModel.UpdateBookmarkCommand);
            //AddMenu("Переименовать", _viewModel.RenameNodeCommand);
            //AddMenu("Удалить", _viewModel.DeleteNodeCommand);
            //_nodeMenu.Items.Add(new ToolStripSeparator());
            AddNodeMenu("Add BookMark", _viewModel.AddBookmarkCommand, null, AppIcon.LinkSymbol);
            AddContextFolderMenus();
            _nodeMenu.Items.Add(new ToolStripSeparator());
            AddNodeMenu("Copy", _viewModel.CopySelectedNodesCommand, "Ctrl+C", AppIcon.Copy);
            var copyLink = new ToolStripMenuItem("Copy Link") { Name = "CopyNodeLink" };
            copyLink.Click += (_, __) => CopyCurrentNodeLink();
            _nodeMenu.Items.Add(copyLink);
            AddNodeMenu("Paste", _viewModel.PasteNodesCommand, "Ctrl+V", AppIcon.Paste);
            //AddJsonMenu();
            AddNodeMenu("Copy JSON", _viewModel.CopySelectedNodesAsJsonCommand, null, AppIcon.Copy);
            AddNodeMenu("Del", _viewModel.DeleteNodeCommand);
            _nodeMenu.Items[_nodeMenu.Items.Count - 1].Name = "StandardDeleteNode";
            _nodeMenu.Items.Add(new ToolStripSeparator());
            AddColorMenu();
            AddTagMenu();
            AddPropertiesMenu();

            BuildGroupMenu();
        }

        private void AddImportSessionMenus()
        {
            foreach (var pair in new[]
            {
                new KeyValuePair<ImportSessionCommand, string>(ImportSessionCommand.Open, "Открыть"),
                new KeyValuePair<ImportSessionCommand, string>(ImportSessionCommand.Resume, "Продолжить"),
                new KeyValuePair<ImportSessionCommand, string>(ImportSessionCommand.Pause, "Остановить"),
                new KeyValuePair<ImportSessionCommand, string>(ImportSessionCommand.Delete, "Удалить")
            })
            {
                var command = pair.Key;
                var item = new ToolStripMenuItem(pair.Value)
                    { Name = "ImportSession" + command, Visible = false };
                item.Click += (_, __) =>
                {
                    var current = GetCurrentItem();
                    if (current?.IsImportSession == true)
                        ImportSessionCommandRequested?.Invoke(this,
                            new ImportSessionCommandEventArgs(command, current.ImportSessionId));
                };
                _nodeMenu.Items.Add(item);
            }
            _nodeMenu.Items.Add(new ToolStripSeparator
                { Name = "ImportSessionSeparator", Visible = false });
        }

        private void BuildGroupMenu()
        {
            AddGroupMenu("Add Set", _viewModel.AddSetCommand);
            //_groupMenu.Items.Add(new ToolStripSeparator());
            AddRenameGroupMenu();
            AddGroupMenu("Del Set", _viewModel.DeleteSetCommand);
            _groupMenu.Items.Add(new ToolStripSeparator());
            AddGroupMenu("Move Left", _viewModel.MoveSetUpCommand);
            AddGroupMenu("Move Right", _viewModel.MoveSetDownCommand);

            _groupMenu.Items.Add(new ToolStripSeparator());
            AddGroupMenu("Copy JSON", _viewModel.CopySelectedNodesAsJsonCommand, null, AppIcon.Copy);
            AddGroupMenu("Paste", _viewModel.PasteNodesCommand, "Ctrl+V", AppIcon.Paste);
            _groupMenu.Items.Add(new ToolStripSeparator());
            AddRegenerateAllIdsMenu();

            _groupMenu.Opening += (_, e) =>
            {
                SelectGroupMenuTarget();

                foreach (ToolStripItem item in _groupMenu.Items)
                {
                    if (item is ToolStripMenuItem menuItem)
                    {
                        if (string.Equals(menuItem.Name, "RenameGroupMenuItem", StringComparison.Ordinal))
                        {
                            menuItem.Enabled = _viewModel.SelectedSet != null;
                            continue;
                        }

                        var command = menuItem.Tag as WpfCommand;
                        menuItem.Enabled = command == null || command.CanExecute(null);
                    }
                }
            };
        }


        private void AddRegenerateAllIdsMenu()
        {
            var item = new ToolStripMenuItem("Обновить все Id")
            {
                Name = "RegenerateAllIdsMenuItem",
                Tag = _viewModel.RegenerateAllIdsCommand
            };

            item.Click += (_, __) =>
            {
                var result = MessageBox.Show(
                    this,
                    "Все Id будут заново сформированы из текущих имен элементов. " +
                    "Локальные настройки других решений, использующих этот workspace, могут стать недействительными. Продолжить?",
                    "Обновить все Id",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);

                if (result != DialogResult.Yes) return;

                Execute(_viewModel.RegenerateAllIdsCommand, null);
                RefreshAll();
            };

            _groupMenu.Items.Add(item);
        }

        private void AddRenameGroupMenu()
        {
            var item = new ToolStripMenuItem("Rename")
            {
                Name = "RenameGroupMenuItem"
            };

            item.Click += (_, __) =>
            {
                SelectGroupMenuTarget();

                var button = FindGroupButton(_viewModel.SelectedSet);
                if (button != null)
                {
                    BeginRenameGroup(button);
                }
            };

            _groupMenu.Items.Add(item);
        }


        private void AddSyncWithCurrentPositionMenu()
        {
            var item = new ToolStripMenuItem("Синхронизировать с текущей позицией")
            {
                Tag = _viewModel.SyncWithCurrentPositionCommand,
                Image = IconProvider.Get(AppIcon.Sync, this, 16)
            };

            item.Click += async (_, __) =>
            {
                var current = GetCurrentItem();
                if (current == null)
                {
                    return;
                }

                await _viewModel.SyncWithCurrentPositionAsync(current);
                RebuildTree();
                RefreshStatus();
            };

            _nodeMenu.Items.Add(item);
        }

        private void AddTagMenu()
        {
            _tagsMenu.DropDownItems.Add(new ToolStripMenuItem("Загрузка...") { Enabled = false });
            _tagsMenu.DropDownOpening += (_, __) => BuildTagMenu();
            _nodeMenu.Items.Add(_tagsMenu);
        }

        private void BuildTagMenu()
        {
            _tagsMenu.DropDownItems.Clear();
            var selected = _viewModel.SelectedNodes?.Where(x => x != null && !x.IsLocalOnly).ToList() ?? new List<DocumentItem>();
            foreach (var tag in _viewModel.Tags.Where(x => x != null))
            {
                var all = selected.Count > 0 && selected.All(x => x.TagIds.Any(id => string.Equals(id, tag.Id, StringComparison.OrdinalIgnoreCase)));
                var some = selected.Any(x => x.TagIds.Any(id => string.Equals(id, tag.Id, StringComparison.OrdinalIgnoreCase)));
                var item = new ToolStripMenuItem(tag.Name) { Checked = all, CheckState = all ? CheckState.Checked : some ? CheckState.Indeterminate : CheckState.Unchecked, Tag = tag };
                item.Click += async (_, __) => { await _viewModel.ToggleTagAsync(tag.Id); RebuildTree(); };
                _tagsMenu.DropDownItems.Add(item);
            }
            _tagsMenu.DropDownItems.Add(new ToolStripSeparator());
            var add = new ToolStripMenuItem("Add new tag...");
            add.Click += async (_, __) =>
            {
                var name = _viewModel.Prompt("Новый тег", "Название:");
                if (string.IsNullOrWhiteSpace(name)) return;
                try { var tag = await _viewModel.AddTagAsync(name); await _viewModel.ToggleTagAsync(tag.Id); RebuildTree(); }
                catch (Exception ex) { MessageBox.Show(ex.GetBaseException().Message, "Теги", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            _tagsMenu.DropDownItems.Add(add);
            var manage = new ToolStripMenuItem("Manage tags...");
            manage.Click += (_, __) => { using (var dialog = new TagManagerDialog(_viewModel)) dialog.ShowDialog(this); RebuildTree(); };
            _tagsMenu.DropDownItems.Add(manage);
        }

        private void BuildFilterTagMenu()
        {
            _filterTagsButton.DropDown.ImageScalingSize = new Size(DpiIconSize, DpiIconSize);
            _filterTagsButton.DropDownItems.Clear();
            var clear = new ToolStripMenuItem("Без фильтра") { Image = CreateTagFilterImage(null, _filterTagIds.Count == 0), ImageScaling = ToolStripItemImageScaling.None };
            clear.Click += (_, __) => { _filterTagIds.Clear(); BuildFilterTagMenu(); RebuildTree(); SaveLocalState(); };
            _filterTagsButton.DropDownItems.Add(clear);
            _filterTagsButton.DropDownItems.Add(new ToolStripSeparator());
            foreach (var tag in _viewModel.Tags.Where(x => x != null))
            {
                var item = new ToolStripMenuItem(tag.Name) { Tag = tag, Image = CreateTagFilterImage(tag, _filterTagIds.Contains(tag.Id)), ImageScaling = ToolStripItemImageScaling.None };
                item.Click += (_, __) => { if (!_filterTagIds.Add(tag.Id)) _filterTagIds.Remove(tag.Id); _filterTagsButton.Text = _filterTagIds.Count == 0 ? "Теги: без фильтра" : "Теги: " + _filterTagIds.Count; RebuildTree(); SaveLocalState(); };
                _filterTagsButton.DropDownItems.Add(item);
            }
        }
        private Image CreateTagFilterImage(TagDefinition tag, bool isChecked)
        {
            var height = DpiService.Scale(this, 16);
            var iconSize = DpiService.Scale(this, 16);
            var iconLeft = DpiService.Scale(this, 20);
            var bitmap = new Bitmap(DpiService.Scale(this, 36), height);
            bitmap.SetResolution(DeviceDpi, DeviceDpi);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Transparent);
                DrawFilterCheckBox(graphics, isChecked);
                if (tag != null) graphics.DrawImage(TagIconProvider.Get(tag.Icon, iconSize), iconLeft, (height - iconSize) / 2, iconSize, iconSize);
            }
            return bitmap;
        }
        private void AddColorMenu()
        {
            var colorMenu = new ToolStripMenuItem("Цвет");
            foreach (var definition in BookmarkColorService.All)
                AddColorMenuItem(colorMenu, definition.Name, definition.Value);
            _nodeMenu.Items.Add(colorMenu);
        }

        private void AddColorMenuItem(ToolStripMenuItem parent, string text, BookmarkColor color)
        {
            var item = new ToolStripMenuItem(text)
            {
                Tag = color,
                Image = CreateColorSwatch(color, DpiService.Scale(this, 16), DeviceDpi)
            };

            _colorMenuItems[color] = item;

            item.Click += async (_, __) =>
            {
                var selected = _viewModel.SelectedNodes?.ToList() ?? new List<DocumentItem>();
                if (selected.Count == 0)
                {
                    var current = GetCurrentItem();
                    if (current != null)
                    {
                        selected.Add(current);
                    }
                }

                foreach (var bookmark in selected)
                {
                    bookmark.Color = color;
                }

                await _viewModel.SaveAsync();
                _tree.Invalidate();
            };

            parent.DropDownItems.Add(item);
        }

        private static Image CreateColorSwatch(BookmarkColor color, int size, int dpi)
        {
            var bitmap = new Bitmap(size, size);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Transparent);
                var inset = Math.Max(1, (int)Math.Round(2 * dpi / 96f));
                var rectangle = new Rectangle(inset, inset, Math.Max(1, size - inset * 2 - 1), Math.Max(1, size - inset * 2 - 1));
                using (var brush = new SolidBrush(GetBookmarkColor(color)))
                {
                    graphics.FillRectangle(brush, rectangle);
                }

                graphics.DrawRectangle(Pens.Black, rectangle);
                if (color == BookmarkColor.None)
                {
                    graphics.DrawLine(Pens.Gray, rectangle.Left, rectangle.Bottom, rectangle.Right, rectangle.Top);
                }
            }

            return bitmap;
        }

        private static Color GetBookmarkColor(BookmarkColor color) => BookmarkColorService.GetColor(color);

        private void AddPropertiesMenu()
        {
            var item = new ToolStripMenuItem("Properties...")
            {
                Image = IconProvider.Get(AppIcon.Properties, this, 16)
            };
            item.Click += delegate { ShowBookmarkProperties(GetCurrentItem()); };
            _nodeMenu.Items.Add(item);
        }

        private void AddContextFolderMenus()
        {
            AddNodeMenu("Add Folder", _viewModel.AddFolderCommand, null, AppIcon.Folder);
            _addSolutionFolderMenuItem = AddContextFolderMenu("Add Folder <Solution>", ActiveDocumentFolderKind.Solution);
            _addProjectFolderMenuItem = AddContextFolderMenu("Add Folder <Project>", ActiveDocumentFolderKind.Project);
            _addFileFolderMenuItem = AddContextFolderMenu("Add Folder <File>", ActiveDocumentFolderKind.File);
            _addClassFolderMenuItem = AddContextFolderMenu("Add Folder <Class>", ActiveDocumentFolderKind.Class);
        }

        private ToolStripMenuItem AddContextFolderMenu(string text, ActiveDocumentFolderKind kind)
        {
            var item = new ToolStripMenuItem(text)
            {
                Tag = kind,
                Image = IconProvider.Get(
                    kind == ActiveDocumentFolderKind.File ? AppIcon.FolderLinkFile :
                    kind == ActiveDocumentFolderKind.Class ? AppIcon.FolderLinkSymbol : AppIcon.Folder,
                    16)
            };

            item.Click += async (_, __) =>
            {
                if (ReferenceEquals(_selectionTree, _pinTree)) return;
                await _viewModel.CreateFolderFromActiveDocumentAsync(kind, GetCurrentItem());
                RebuildTree();
                RefreshStatus();
            };

            _nodeMenu.Items.Add(item);
            return item;
        }

        private async void RefreshContextFolderMenuTexts()
        {
            if (_addSolutionFolderMenuItem == null || _addProjectFolderMenuItem == null || _addFileFolderMenuItem == null || _addClassFolderMenuItem == null)
            {
                return;
            }
            if (ReferenceEquals(_selectionTree, _pinTree)) return;

            _addSolutionFolderMenuItem.Text = "Add Folder <Solution>";
            _addProjectFolderMenuItem.Text = "Add Folder <Project>";
            _addFileFolderMenuItem.Text = "Add Folder <File>";
            _addClassFolderMenuItem.Text = "Add Folder <Class>";

            var context = await _viewModel.GetActiveDocumentContextAsync();
            if (ReferenceEquals(_selectionTree, _pinTree)) return;
            if (context == null)
            {
                _addSolutionFolderMenuItem.Enabled = false;
                _addProjectFolderMenuItem.Enabled = false;
                _addFileFolderMenuItem.Enabled = false;
                _addClassFolderMenuItem.Enabled = false;
                return;
            }

            ApplyContextFolderMenuText(_addSolutionFolderMenuItem, context.SolutionName, "Solution");
            ApplyContextFolderMenuText(_addProjectFolderMenuItem, context.ProjectName, "Project");
            ApplyContextFolderMenuText(_addFileFolderMenuItem, context.FileName, "File");
            ApplyContextFolderMenuText(_addClassFolderMenuItem, context.ClassName, "Class");
        }

        private static void ApplyContextFolderMenuText(ToolStripMenuItem item, string name, string fallback)
        {
            var hasName = !string.IsNullOrWhiteSpace(name);
            item.Text = $"Add Folder <{(hasName ? name.Trim() : fallback)}>";
            item.Enabled = hasName;
        }

        private void AddJsonMenu()
        {
            var jsonMenu = new ToolStripMenuItem("Json");
            AddSubMenu(jsonMenu, "Copy", _viewModel.CopySelectedNodesAsJsonCommand);
            AddSubMenu(jsonMenu, "Paste", _viewModel.PasteNodesFromJsonCommand);
            _nodeMenu.Items.Add(jsonMenu);
        }

        private void AddSubMenu(ToolStripMenuItem parent, string text, WpfCommand command)
        {
            var item = new ToolStripMenuItem(text)
            {
                Tag = command
            };

            item.Click += (_, __) => Execute(command, GetCurrentItem());
            parent.DropDownItems.Add(item);
        }

        private async void ShowBookmarkProperties(DocumentItem item)
        {
            if (item == null)
            {
                return;
            }

            item = _viewModel.ResolvePin(item);
            if (item == null)
            {
                return;
            }

            var itemSet = _viewModel.GetSetContainingNode(item) ?? _viewModel.SelectedSet;
            var itemParent = _viewModel.GetParentFolder(item);

            using (var dialog = new BookmarkPropertiesDialog(
                item,
                _viewModel.Sets,
                itemSet,
                itemParent,
                item))
            {
                var result = dialog.ShowDialog(this);
                if (result != DialogResult.OK)
                {
                    return;
                }

                dialog.ApplyTo(item);
                await _viewModel.MoveExistingNodeAsync(item, dialog.SelectedSet, dialog.SelectedParent);
                RebuildTree();
                LoadPropertiesPanel(item);
                RefreshStatus();
            }
        }

        private void AddGroupMenu(string text, WpfCommand command, string shortcut = null, AppIcon? icon = null)
        {
            var item = new ToolStripMenuItem(text)
            {
                Image = icon.HasValue ? IconProvider.Get(icon.Value, DpiIconSize) : null,
                Tag = command
            };
            
            if (!string.IsNullOrEmpty(shortcut)) item.ShortcutKeyDisplayString = shortcut;

            item.Click += (_, __) =>
            {
                SelectGroupMenuTarget();
                Execute(command, null);
                RefreshAll();
            };

            _groupMenu.Items.Add(item);
        }


        private ToolStripButton FindGroupButton(DocumentItem set)
        {
            if (set == null)
            {
                return null;
            }

            return _standardGroupsStrip.Items.OfType<ToolStripButton>()
                .Concat(_groupsStrip.Items.OfType<ToolStripButton>())
                .FirstOrDefault(x => ReferenceEquals(x.Tag, set));
        }

        private void GroupButton_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right)
            {
                return;
            }

            var button = sender as ToolStripButton;
            if (button == null)
            {
                return;
            }

            _groupMenu.Tag = button.Tag as DocumentItem;
            SelectSetFromButton(button);
            _groupMenu.Show(Cursor.Position);
        }

        private void GroupsStrip_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right)
            {
                return;
            }

            var item = _groupsStrip.GetItemAt(e.Location) as ToolStripButton;
            if (item != null && item.Tag is DocumentItem)
            {
                return;
            }

            _groupMenu.Tag = null;
            _groupMenu.Show(_groupsStrip, e.Location);
        }

        private void SelectGroupMenuTarget()
        {
            if (_groupMenu.Tag is DocumentItem set && !ReferenceEquals(_viewModel.SelectedSet, set))
            {
                _viewModel.SelectedSet = set;
                UpdateGroupButtonsChecked();
                RebuildTree();
                RefreshStatus();
            }
        }

        private void UpdateGroupButtonsChecked()
        {
            foreach (var strip in new[] { _standardGroupsStrip, _groupsStrip })
            foreach (ToolStripItem item in strip.Items)
            {
                if (item is ToolStripButton groupButton)
                {
                    if (Equals(groupButton.Tag, SetsOverviewTag))
                        groupButton.Checked = _showSetsOverview;
                    else if (groupButton.Tag is DocumentItem group)
                        groupButton.Checked = !_showSetsOverview && ReferenceEquals(group, _viewModel.SelectedSet);
                }
            }

            ApplyGroupsOverflowPolicy();
        }

        private void ApplyGroupsOverflowPolicy()
        {
            ToolStripItem activeItem = null;

            foreach (ToolStripItem item in _groupsStrip.Items)
            {
                if (item is ToolStripSeparator)
                {
                    item.Overflow = ToolStripItemOverflow.Never;
                    continue;
                }

                if (!(item is ToolStripButton button))
                {
                    continue;
                }

                var isFullTree = Equals(button.Tag, SetsOverviewTag);
                var isAddButton = Equals(button.Tag, AddGroupTag);
                var isActive = button.Checked;

                button.Overflow = isFullTree || isAddButton || isActive
                    ? ToolStripItemOverflow.Never
                    : ToolStripItemOverflow.AsNeeded;

                if (isActive)
                {
                    activeItem = button;
                }
            }

            _groupsStrip.PerformLayout();

            // Повторная разметка после смены Overflow гарантирует, что активная вкладка
            // будет возвращена из overflow-меню в основную полосу.
            if (activeItem != null)
            {
                activeItem.Invalidate();
            }

            ConfigureGroupsOverflow();

            _groupsStrip.Invalidate();
        }
        
        private void ConfigureGroupsOverflow()
        {
            //TODO: выпадающий список групп (когда кнопки не влезают) хотелось в одну колонку - не работает все равно несколько групп в строке
            var overflowButton = _groupsStrip.OverflowButton;

            if (overflowButton?.DropDown == null)
                return;

            overflowButton.DropDown.LayoutStyle =
                ToolStripLayoutStyle.VerticalStackWithOverflow;

            overflowButton.DropDown.AutoSize = true;
            overflowButton.DropDown.MaximumSize = new Size(350, 0);
        }

        private void AddNodeMenu(string text, WpfCommand command, string shortcut = null, AppIcon? icon = null)
        {
            var item = new ToolStripMenuItem(text)
            {
                Image = icon.HasValue ? IconProvider.Get(icon.Value, DpiIconSize) : null
            };
            if (!string.IsNullOrEmpty(shortcut)) item.ShortcutKeyDisplayString = shortcut;
            item.Click += (_, __) => Execute(command, GetCurrentItem());
            _nodeMenu.Items.Add(item);
        }

        private async Task OpenDocSetAsync()
        {
            var directory = NativeFolderDialog.Show(this,
                "Выберите каталог *.DocSets",
                _viewModel.SolutionDirectory);
            if (string.IsNullOrWhiteSpace(directory)) return;
            try
            {
                if (!await _viewModel.OpenDocSetAsync(directory)) return;
                _showSetsOverview = false;
                ClearFindResults();
                RefreshAll();
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message, "Открытие DocSet",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task CreateDocSetAsync()
        {
            var parentPath = NativeFolderDialog.Show(this,
                "Выберите каталог для нового DocSet",
                _viewModel.SolutionDirectory);
            if (string.IsNullOrWhiteSpace(parentPath)) return;
            var name = _viewModel.Prompt("Новый DocSet", "Название:", "New");
            if (string.IsNullOrWhiteSpace(name)) return;
            var safeName = string.Concat(name.Trim().Select(character =>
                System.IO.Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
            var directory = System.IO.Path.Combine(parentPath,
                safeName + DirectoryDocSetStore.DirectorySuffix);
            try
            {
                if (!await _viewModel.CreateDocSetAsync(directory, name)) return;
                _showSetsOverview = false;
                ClearFindResults();
                RefreshAll();
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message, "Создание DocSet",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void WireEvents()
        {
            _openDocSetButton.Click += async (_, __) => await OpenDocSetAsync();
            _createDocSetButton.Click += async (_, __) => await CreateDocSetAsync();
            _workspaceCombo.SelectedIndexChanged += async (_, __) =>
            {
                if (_refreshing) return;
                var workspace = _workspaceCombo.SelectedItem as WorkspaceInfo;
                if (workspace == null) return;
                _selectionTree = _tree;
                _showSetsOverview = false;
                ClearFindResults();
                await _viewModel.SelectWorkspaceAsync(workspace);
                RefreshAll();
            };

            WireBookmarkTreeEvents(_tree);
            WireTreeActivationBehavior();
            _tree.ColumnWidthChanged += (_, __) => SaveColumnLayout();
            _tree.ColumnReordered += (_, __) => SaveColumnLayout();
            _contentSplit.SplitterMoved += (_, __) => SaveSplitterPosition();

            _propertiesSaveTimer.Interval = 500;
            _propertiesSaveTimer.Tick += async (_, __) =>
            {
                _propertiesSaveTimer.Stop();
                if (!_classicProperties.IsActive) return;
                var undoDescription = _classicProperties.GetPendingChangeDescription();
                if (undoDescription != null) _viewModel.CaptureUndoState(undoDescription);
                if (_classicProperties.ApplyToCurrentItem())
                {
                    _viewModel.MarkBookmarkModified(_classicProperties.CurrentItem);
                    await _viewModel.SaveAsync();
                    RebuildTree();
                    RefreshStatus();
                }
            };
            _propertiesPanel.ItemChanged += (_, __) =>
            {
                if (!_classicProperties.IsActive) return;
                _propertiesSaveTimer.Stop();
                _propertiesSaveTimer.Start();
            };
            _propertiesPanel.ColorChanged += async (_, __) =>
            {
                if (!_classicProperties.IsActive) return;
                var targets = GetSelectedPropertyTargets(GetCurrentItem());
                await _viewModel.SetColorAsync(targets, _propertiesPanel.SelectedColor);
                _tree.Invalidate();
                LoadPropertiesPanel(GetCurrentItem());
                RefreshStatus();
            };
            _propertiesPanel.PinChanged += async (_, __) =>
            {
                if (!_classicProperties.IsActive) return;
                var current = GetCurrentItem();
                var targets = GetSelectedPropertyTargets(current);
                if (targets.Count == 0) return;

                await _viewModel.SetPinnedAsync(targets, _propertiesPanel.RequestedPinState);
                RebuildTree();
                LoadPropertiesPanel(current);
                RefreshStatus();
            };
            _propertiesPanel.RefreshCodeRequested += async (_, __) =>
            {
                if (!_classicProperties.IsActive) return;
                var current = _classicProperties.CurrentItem ?? GetCurrentItem();
                if (current == null)
                {
                    return;
                }

                await _viewModel.SyncWithCurrentPositionAsync(current);
                LoadPropertiesPanel(current);
                RebuildTree();
                RefreshStatus();
            };
            _propertiesPanel.PreviewRequested += async (_, __) =>
            {
                if (_classicProperties.IsActive && _propertiesVisible &&
                    _propertiesTabs.SelectedTab?.Controls.Contains(_propertiesPanel) == true)
                {
                    await RefreshLivePreviewAsync();
                }
            };
            _propertiesPanel.SymbolLinkClicked += async symbol =>
            {
                if (!_classicProperties.IsActive) return;
                var current = _classicProperties.CurrentItem ?? GetCurrentItem();
                await _viewModel.OpenSymbolAsync(current, symbol);
            };
            _propertiesPanel.Leave += async (_, __) =>
            {
                if (!_classicProperties.IsActive) return;
                _propertiesSaveTimer.Stop();
                var undoDescription = _classicProperties.GetPendingChangeDescription();
                if (undoDescription != null) _viewModel.CaptureUndoState(undoDescription);
                if (_classicProperties.ApplyToCurrentItem())
                {
                    _viewModel.MarkBookmarkModified(_classicProperties.CurrentItem);
                    await _viewModel.SaveAsync();
                    RebuildTree();
                    RefreshStatus();
                }
            };

            _experimentalPropertiesSaveTimer.Interval = 500;
            _experimentalPropertiesSaveTimer.Tick += async (_, __) =>
            {
                _experimentalPropertiesSaveTimer.Stop();
                await SaveExperimentalPropertiesAsync();
            };
            _experimentalPropertiesPanel.ItemChanged += (_, __) =>
            {
                _experimentalPropertiesSaveTimer.Stop();
                _experimentalPropertiesSaveTimer.Interval = 500;
                _experimentalPropertiesSaveTimer.Start();
            };
            _experimentalPropertiesPanel.FolderChanged += async (_, __) =>
            {
                _experimentalPropertiesSaveTimer.Stop();
                (_selectionTree ?? _tree).CurrentEditorOwner?.EndEdit(applyChanges: true);
                await SaveExperimentalPropertiesAsync();
            };
            _experimentalPropertiesPanel.ColorChanged += async (_, __) =>
            {
                var targets = GetSelectedPropertyTargets(GetCurrentItem());
                await _viewModel.SetColorAsync(targets, _experimentalPropertiesPanel.SelectedColor);
                _tree.Invalidate();
                LoadPropertiesPanel(GetCurrentItem());
                RefreshStatus();
            };
            _experimentalPropertiesPanel.PinChanged += async (_, __) =>
            {
                var current = GetCurrentItem();
                var targets = GetSelectedPropertyTargets(current);
                if (targets.Count == 0) return;

                await _viewModel.SetPinnedAsync(targets, _experimentalPropertiesPanel.RequestedPinState);
                RebuildTree();
                LoadPropertiesPanel(current);
                RefreshStatus();
            };
            _experimentalPropertiesPanel.RefreshCodeRequested += async (_, __) =>
            {
                var current = _experimentalPropertiesPanel.CurrentItem ?? GetCurrentItem();
                if (current == null) return;

                await _viewModel.SyncWithCurrentPositionAsync(current);
                LoadPropertiesPanel(current);
                RebuildTree();
                RefreshStatus();
            };
            _experimentalPropertiesPanel.PreviewRequested += async (_, __) =>
            {
                if (_externalDocking ||
                    (_propertiesVisible && _experimentalPropertiesPanel.Visible))
                {
                    await RefreshExperimentalLivePreviewAsync();
                }
            };
            _experimentalPropertiesPanel.SymbolLinkClicked += async symbol =>
            {
                var current = _experimentalPropertiesPanel.CurrentItem ?? GetCurrentItem();
                await _viewModel.OpenSymbolAsync(current, symbol);
            };
            _experimentalPropertiesPanel.Leave += async (_, __) =>
            {
                _experimentalPropertiesSaveTimer.Stop();
                var undoDescription = _experimentalPropertiesPanel.GetPendingChangeDescription();
                if (undoDescription != null) _viewModel.CaptureUndoState(undoDescription);
                if (_experimentalPropertiesPanel.ApplyToCurrentItem())
                {
                    _viewModel.MarkBookmarkModified(_experimentalPropertiesPanel.CurrentItem);
                    await _viewModel.SaveAsync();
                    RebuildTree();
                    RefreshStatus();
                }
            };
            _propertiesTabs.SelectedIndexChanged += (_, __) =>
            {
                _propertiesSaveTimer.Stop();
                _experimentalPropertiesSaveTimer.Stop();

                var changed = false;
                var classicDescription = _classicProperties.GetPendingChangeDescription();
                if (classicDescription != null) _viewModel.CaptureUndoState(classicDescription);
                var classicChanged = _classicProperties.ApplyToCurrentItem();
                if (classicChanged) _viewModel.MarkBookmarkModified(_classicProperties.CurrentItem);
                changed |= classicChanged;

                var experimentalDescription = _experimentalPropertiesPanel.GetPendingChangeDescription();
                if (experimentalDescription != null) _viewModel.CaptureUndoState(experimentalDescription);
                var experimentalChanged = _experimentalPropertiesPanel.ApplyToCurrentItem();
                if (experimentalChanged) _viewModel.MarkBookmarkModified(_experimentalPropertiesPanel.CurrentItem);
                changed |= experimentalChanged;
                if (changed)
                {
                    _ = _viewModel.SaveAsync();
                    RebuildTree();
                    RefreshStatus();
                }

                LoadPropertiesPanel(GetCurrentItem());
            };
            _experimentalPropertiesPanel.OpenJoditWindowRequested += async (_, __) =>
            {
                await _experimentalPropertiesPanel.CommitPendingCommentAsync();
                OpenJoditWindowRequested?.Invoke(this, EventArgs.Empty);
            };
            _experimentalPropertiesPanel.LayoutStateChanged += (_, __) =>
            {
                if (_localStateRestored) SaveLocalState();
            };

            _nodeMenu.Opening += (_, e) =>
            {
                SyncSelectionFromTree(_nodeMenu.SourceControl as TreeViewAdv);
                RefreshContextFolderMenuTexts();
                var current = GetCurrentItem();
                UpdateImportSessionMenus(current);
                UpdateColorMenuChecks(current);
                UpdateNodeMenuEnabled(_nodeMenu.Items, current);
                var goToOriginal = _nodeMenu.Items.Find("GoToPinOriginal", false).FirstOrDefault();
                if (goToOriginal != null) goToOriginal.Visible = current?.IsPinItem == true;
                var copyLink = _nodeMenu.Items.Find("CopyNodeLink", false).FirstOrDefault();
                var linkTarget = _viewModel.ResolvePin(current) ?? current;
                if (copyLink != null) copyLink.Enabled = linkTarget != null &&
                    !linkTarget.IsLocalOnly && !string.IsNullOrWhiteSpace(linkTarget.Id);
            };
        }

        private void WireBookmarkTreeEvents(TreeViewAdv tree)
        {
            tree.SelectionChanged += (_, __) =>
            {
                if (_selectingFromFind || _refreshing) return;
                if (Control.MouseButtons != MouseButtons.None)
                {
                    if (!_treeMouseSelectionPending)
                        _treeSelectionBeforeMouseGesture = _viewModel.SelectedNodes?.Where(x => x != null).ToList() ?? new List<DocumentItem>();
                    _treeMouseSelectionPending = true;
                    return;
                }
                SyncSelectionFromTree(tree);
            };
            tree.Collapsing += Tree_Collapsing;
            tree.ItemDrag += (_, e) => BeginTreeDrag(tree, e.Item as TreeNodeAdv[]);
            tree.DragOver += Tree_DragOver;
            tree.DragDrop += Tree_DragDrop;
            tree.KeyDown += Tree_KeyDown;
            tree.MouseUp += Tree_MouseUp;
        }

        private void UpdateImportSessionMenus(DocumentItem current)
        {
            var session = current?.IsImportSession == true
                ? _viewModel.FindImportSession(current.ImportSessionId) : null;
            var standardDelete = _nodeMenu.Items.Find("StandardDeleteNode", false).FirstOrDefault();
            if (standardDelete != null) standardDelete.Visible = session == null;
            foreach (ToolStripItem item in _nodeMenu.Items)
            {
                if (!item.Name.StartsWith("ImportSession", StringComparison.Ordinal)) continue;
                item.Visible = session != null;
                if (session == null) continue;
                if (item.Name.EndsWith("Resume", StringComparison.Ordinal))
                    item.Enabled = session.Status == ImportSessionStatus.Paused ||
                        session.Status == ImportSessionStatus.Interrupted ||
                        session.Status == ImportSessionStatus.Failed ||
                        session.Status == ImportSessionStatus.Completed &&
                        !session.LinkResolutionCompleted;
                else if (item.Name.EndsWith("Pause", StringComparison.Ordinal))
                    item.Enabled = session.Status == ImportSessionStatus.Running ||
                        session.Status == ImportSessionStatus.Pausing;
            }
        }

        private void CopyCurrentNodeLink()
        {
            var item = _viewModel.ResolvePin(GetCurrentItem()) ?? GetCurrentItem();
            if (item == null || item.IsLocalOnly || string.IsNullOrWhiteSpace(item.Id)) return;
            var url = "https://docsets.local/bookmark/" + Uri.EscapeDataString(item.Id);
            var caption = string.IsNullOrWhiteSpace(item.Name) ? url : item.Name;
            var html = "<a href=\"" + System.Net.WebUtility.HtmlEncode(url) + "\">" +
                System.Net.WebUtility.HtmlEncode(caption) + "</a>";
            var data = new DataObject();
            data.SetData(DataFormats.UnicodeText, url);
            data.SetData(DataFormats.Text, url);
            data.SetData(DataFormats.Html, HtmlWebEditorCommentControl.BuildClipboardHtml(html));
            Clipboard.SetDataObject(data, true);
        }


        private void Tree_Collapsing(object sender, TreeViewAdvEventArgs e)
        {
            if (_refreshing || e?.Node == null)
                return;

            // A selected descendant would become invisible after this node is collapsed.
            // Move the selection to the collapsing node itself without rebuilding the tree.
            var containsSelectedDescendant = _tree.SelectedNodes.Any(selected =>
                selected != null && !ReferenceEquals(selected, e.Node) && IsDescendantOf(selected, e.Node));

            if (!containsSelectedDescendant)
                return;

            _selectingFromFind = true;
            try
            {
                _tree.ClearSelection();
                e.Node.IsSelected = true;
                _tree.SelectedNode = e.Node;
                _tree.EnsureVisible(e.Node);
            }
            finally
            {
                _selectingFromFind = false;
            }

            // SelectionChanged was intentionally suppressed above. Synchronize the model and
            // the per-tab selection cache directly; this operation must not rebuild the tree.
            SyncSelectionFromTree();
        }

        private static bool IsDescendantOf(TreeNodeAdv node, TreeNodeAdv ancestor)
        {
            for (var current = node.Parent; current != null; current = current.Parent)
            {
                if (ReferenceEquals(current, ancestor))
                    return true;
            }

            return false;
        }

        private void UpdateColorMenuChecks(DocumentItem current)
        {
            foreach (var pair in _colorMenuItems)
            {
                pair.Value.Checked = current != null && current.Color == pair.Key;
            }
        }

        private void UpdateNodeMenuEnabled(ToolStripItemCollection items, DocumentItem current)
        {
            foreach (ToolStripItem item in items)
            {
                if (item is ToolStripMenuItem menuItem)
                {
                    var command = menuItem.Tag as WpfCommand ?? GetCommandByText(menuItem.Text);
                    menuItem.Enabled = !(ReferenceEquals(_selectionTree, _pinTree) &&
                        menuItem.Tag is ActiveDocumentFolderKind) &&
                        (command == null || CanExecuteNodeCommand(command, current));

                    if (menuItem.DropDownItems.Count > 0)
                    {
                        UpdateNodeMenuEnabled(menuItem.DropDownItems, current);
                        menuItem.Enabled = menuItem.DropDownItems.OfType<ToolStripItem>().Any(x => x.Enabled);
                    }
                }
            }
        }

        private WpfCommand GetCommandByText(string text)
        {
            switch (text)
            {
                case "Открыть": return _viewModel.OpenBookmarkCommand;
                case "Обновить": return _viewModel.UpdateBookmarkCommand;
                case "Переименовать": return _viewModel.RenameNodeCommand;
                case "Добавить вложенную папку": return _viewModel.AddChildFolderCommand;
                case "Добавить закладку сюда": return _viewModel.AddBookmarkCommand;
                case "Копировать": return _viewModel.CopySelectedNodesCommand;
                case "Вставить": return _viewModel.PasteNodesCommand;
                case "Copy": return _viewModel.CopySelectedNodesAsJsonCommand;
                case "Paste": return _viewModel.PasteNodesFromJsonCommand;
                case "Удалить": return _viewModel.DeleteNodeCommand;
                default: return null;
            }
        }

        private string GetViewKey(object owner)
        {
            if (ReferenceEquals(owner, _setsOverviewExpansionOwner)) return "full-tree";
            return (owner as DocumentItem)?.Id ?? "";
        }

        private void RestoreLocalState()
        {
            var local = _viewModel.SolutionState;
            _searchPanel.Results.RestoreColumns(local.SearchColumns, local.SearchSortColumn, local.SearchSortDescending);
            ApplyFindSorting();
            _showSetsOverview = string.Equals(local.ActiveViewId, "full-tree", StringComparison.OrdinalIgnoreCase);
            if (!_showSetsOverview)
            {
                var set = _viewModel.Sets.FirstOrDefault(x => string.Equals(x.Id, local.ActiveViewId, StringComparison.OrdinalIgnoreCase));
                if (set != null) _viewModel.SelectedSet = set;
                else _showSetsOverview = true;
            }

            if (Enum.TryParse(local.ActivationMode, out TreeActivationMode mode))
                _treeActivationMode = mode;
            _filterTextBox.Text = local.FilterText ?? string.Empty;
            _filterColors.Clear();
            foreach (var color in local.FilterColors ?? new List<BookmarkColor>()) _filterColors.Add(color);
            _filterTagIds.Clear();
            foreach (var tagId in local.FilterTagIds ?? new List<string>()) _filterTagIds.Add(tagId);
            _filterTagsButton.Text = _filterTagIds.Count == 0 ? "Теги: без фильтра" : "Теги: " + _filterTagIds.Count;
            _recentCurrentSolutionOnly.Checked = local.RecentCurrentSolutionOnly;
            _propertiesVisible = local.PropertiesVisible;
            _contentSplit.Panel2Collapsed = !_propertiesVisible;
            _togglePropertiesButton.Checked = _propertiesVisible;
            _experimentalPropertiesPanel.ApplyLayoutState(
                local.PropertiesSectionOrder,
                local.ExpandedPropertiesSections);
            _experimentalPropertiesPanel.RestoreDockLayout(local.PropertiesDockLayout);
            _experimentalPropertiesPanel.ApplySelectedContentTab(local.PropertiesContentTab);

            var byId = EnumerateItems(_viewModel.Root.Children)
                .Where(x => !string.IsNullOrWhiteSpace(x.Id))
                .GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            _collapsedItemsByView.Clear();
            _selectedItemsByView.Clear();
            foreach (var pair in local.Views ?? new Dictionary<string, TreeViewLocalState>())
            {
                object owner = string.Equals(pair.Key, "full-tree", StringComparison.OrdinalIgnoreCase)
                    ? _setsOverviewExpansionOwner
                    : (object)_viewModel.Sets.FirstOrDefault(x => string.Equals(x.Id, pair.Key, StringComparison.OrdinalIgnoreCase));
                if (owner == null) continue;
                var viewState = pair.Value ?? new TreeViewLocalState();
                var collapsedIds = viewState.CollapsedIds ?? new List<string>();
                if (collapsedIds.Count == 0 && viewState.LegacyExpandedIds != null)
                {
                    var legacyExpanded = new HashSet<string>(viewState.LegacyExpandedIds, StringComparer.OrdinalIgnoreCase);
                    IEnumerable<DocumentItem> viewItems;
                    if (ReferenceEquals(owner, _setsOverviewExpansionOwner))
                        viewItems = EnumerateItems(_viewModel.Root.Children);
                    else
                        viewItems = EnumerateItems(((DocumentItem)owner).Children);

                    collapsedIds = viewItems
                        .Where(x => x != null && x.NodeType == NodeType.Folder && !legacyExpanded.Contains(x.Id))
                        .Select(x => x.Id)
                        .ToList();
                }

                _collapsedItemsByView[owner] = new HashSet<DocumentItem>(collapsedIds.Where(byId.ContainsKey).Select(id => byId[id]));
                _selectedItemsByView[owner] = new HashSet<DocumentItem>((viewState.SelectedIds ?? new List<string>()).Where(byId.ContainsKey).Select(id => byId[id]));
            }
            _localStateRestored = true;
            UpdateFilterColorUi();
            WireTreeActivationBehavior();
        }

        private void CaptureRenderedViewState()
        {
            if (_renderedExpansionOwner == null)
                return;

            var collapsedItems = new HashSet<DocumentItem>();
            foreach (var treeNode in EnumerateTreeNodes(_tree.Root))
            {
                var item = (treeNode.Tag as BookmarkTreeNode)?.Item;
                if (item != null && item.NodeType == NodeType.Folder && !treeNode.IsExpanded)
                    collapsedItems.Add(item);
            }
            _collapsedItemsByView[_renderedExpansionOwner] = collapsedItems;

            var selectedItems = new HashSet<DocumentItem>();
            foreach (var treeNode in _tree.SelectedNodes)
            {
                var item = (treeNode.Tag as BookmarkTreeNode)?.Item;
                if (item != null)
                    selectedItems.Add(item);
            }
            _selectedItemsByView[_renderedExpansionOwner] = selectedItems;
        }

        public void SaveLocalSettings()
        {
            CaptureRenderedViewState();
            SaveLocalState();
        }

        private void SaveLocalState()
        {
            if (!_localStateRestored || !_viewModel.IsLoaded) return;
            var local = _viewModel.SolutionState;
            local.ActiveViewId = _showSetsOverview ? "full-tree" : (_viewModel.SelectedSet?.Id ?? "full-tree");
            local.ActivationMode = _treeActivationMode.ToString();
            local.FilterText = _filterTextBox.Text ?? string.Empty;
            local.FilterColors = _filterColors.ToList();
            local.FilterTagIds = _filterTagIds.ToList();
            local.RecentCurrentSolutionOnly = _recentCurrentSolutionOnly.Checked;
            local.PropertiesVisible = _propertiesVisible;
            local.PropertiesSectionOrder = _experimentalPropertiesPanel.SectionOrder.ToList();
            local.ExpandedPropertiesSections = _experimentalPropertiesPanel.ExpandedSections.ToList();
            local.PropertiesContentTab = _experimentalPropertiesPanel.SelectedContentTab;
            local.PropertiesDockLayout = _experimentalPropertiesPanel.CaptureDockLayout();
            local.SearchColumns = _searchPanel.Results.CaptureColumns();
            local.SearchSortColumn = _searchPanel.Results.SortColumn;
            local.SearchSortDescending = _searchPanel.Results.SortDescending;
            local.Views = new Dictionary<string, TreeViewLocalState>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in _collapsedItemsByView)
            {
                var key = GetViewKey(pair.Key); if (string.IsNullOrWhiteSpace(key)) continue;
                local.Views[key] = new TreeViewLocalState { CollapsedIds = pair.Value.Where(x => x != null).Select(x => x.Id).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList() };
            }
            foreach (var pair in _selectedItemsByView)
            {
                var key = GetViewKey(pair.Key); if (string.IsNullOrWhiteSpace(key)) continue;
                if (!local.Views.TryGetValue(key, out var view)) local.Views[key] = view = new TreeViewLocalState();
                view.SelectedIds = pair.Value.Where(x => x != null).Select(x => x.Id).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            _viewModel.SaveSolutionState();
        }

        public long RefreshAllInvocationCount { get; private set; }
        private long _refreshAllElapsedTicks;
        public TimeSpan TotalRefreshAllDuration =>
            TimeSpan.FromTicks(Interlocked.Read(ref _refreshAllElapsedTicks));

        public void RefreshAll()
        {
            RefreshAllInvocationCount++;
            var refreshStopwatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
            _experimentalPropertiesPanel.SetJoditAssetDirectory(_viewModel.AssetDirectory);
            if (_viewModel.IsLoaded && !_localStateRestored)
                RestoreLocalState();

            _refreshing = true;
            try
            {
                _workspaceCombo.Items.Clear();
                foreach (var workspace in _viewModel.Workspaces)
                {
                    _workspaceCombo.Items.Add(workspace);
                }
                _workspaceCombo.SelectedItem = _viewModel.SelectedWorkspace;

                RefreshGroupsStrip();
            }
            finally { _refreshing = false; }
            RefreshToolbarItems();
            RebuildTree();
            RefreshStatus();
            RestoreSplitterPosition();
            if (_externalDocking)
                _contentSplit.Panel2Collapsed = true;
            }
            finally
            {
                refreshStopwatch.Stop();
                Interlocked.Add(ref _refreshAllElapsedTicks, refreshStopwatch.Elapsed.Ticks);
            }
        }

        public void NavigateToSelectedItem()
        {
            _selectionTree = _tree;
            _showSetsOverview = false;
            RefreshGroupsStrip();
            RebuildTree(preferViewModelSelection: true);
            RefreshStatus();
        }

        private void RefreshToolbarItems()
        {
            _undoButton.Enabled = _viewModel.UndoCommand.CanExecute(null);
            _redoButton.Enabled = _viewModel.RedoCommand.CanExecute(null);
        }


        private void RefreshGroupsStrip()
        {
            _groupsStrip.SuspendLayout();
            try
            {
                _standardGroupsStrip.Items.Clear();
                _groupsStrip.Items.Clear();

                var setsButton = new ToolStripButton("Full-Tree")
                {
                    Tag = SetsOverviewTag,
                    CheckOnClick = false,
                    Checked = _showSetsOverview,
                    DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
                    AutoSize = true,
                    ToolTipText = "Управление наборами и их порядком",
                    Overflow = ToolStripItemOverflow.Never,
                    Image = IconProvider.Get(AppIcon.Folder, this),
                };
                setsButton.Click += (_, __) => SelectSetsOverview();
                _standardGroupsStrip.Items.Add(setsButton);


                AddStandardGroupButton(_viewModel.HistoryRoot, IconProvider.Get(AppIcon.Item, this));
                AddStandardGroupButton(_viewModel.RecentRoot, IconProvider.Get(AppIcon.LinkSymbol, this));
                AddStandardGroupButton(_viewModel.PinRoot, IconProvider.Get(AppIcon.PinOverlay, this));
                AddStandardGroupButton(_viewModel.ImportsRoot, IconProvider.Get(AppIcon.Folder, this));

                foreach (var set in _viewModel.Sets.Where(x => x != null && x.NodeType == NodeType.Folder && !x.IsHistoryRoot && !x.IsRecentRoot && !x.IsPinRoot && !x.IsImportsRoot))
                {
                    var button = new ToolStripButton(set.Name)
                    {
                        Tag = set,
                        CheckOnClick = false,
                        Checked = !_showSetsOverview && ReferenceEquals(set, _viewModel.SelectedSet),
                        DisplayStyle = ToolStripItemDisplayStyle.Text,
                        AutoSize = true,
                        ToolTipText = set.Name,
                        Overflow = ToolStripItemOverflow.AsNeeded
                    };

                    button.Click += (_, __) => SelectSetFromButton(button);
                    button.MouseDown += GroupButton_MouseDown;
                    button.MouseUp += GroupButton_MouseUp;
                    _groupsStrip.Items.Add(button);
                }

                if (_groupsStrip.Items.Count > 0)
                {
                    _groupsStrip.Items.Add(new ToolStripSeparator());
                }

                var addButton = new ToolStripButton("+")
                {
                    Tag = AddGroupTag,
                    DisplayStyle = ToolStripItemDisplayStyle.Text,
                    ToolTipText = "Создать группу",
                    Overflow = ToolStripItemOverflow.Never
                };
                addButton.Click += (_, __) => Execute(_viewModel.AddSetCommand, null);
                _groupsStrip.Items.Add(addButton);
            }
            finally
            {
                _groupsStrip.ResumeLayout();
            }

            ApplyGroupsOverflowPolicy();
        }

        private ToolStripItem AddStandardGroupButton(DocumentItem set, Image icon=null, string toolTip = null)
        {
            if (set == null) return null;
            var button = new ToolStripButton(set.Name)
            {
                Tag = set,
                CheckOnClick = false,
                Checked = !_showSetsOverview && ReferenceEquals(set, _viewModel.SelectedSet),
                DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
                Image = icon != null ? icon: null,
                AutoSize = true,
                ToolTipText = toolTip ?? set.Name,
                Overflow = ToolStripItemOverflow.Never
            };
            button.Click += (_, __) => SelectSetFromButton(button);
            _standardGroupsStrip.Items.Add(button);
            return button;
        }

        private void SelectSetsOverview()
        {
            if (_refreshing)
                return;

            _showSetsOverview = true;
            _viewModel.SolutionState.ActiveViewId = "full-tree";
            _viewModel.SaveSolutionState();
            ClearFindResults();
            UpdateGroupButtonsChecked();
            RebuildTree();
            RefreshStatus();
        }

        private void SelectSetFromButton(ToolStripButton button)
        {
            _selectionTree = _tree;
            if (_refreshing)
            {
                return;
            }

            if (!(button.Tag is DocumentItem set))
            {
                return;
            }

            _refreshing = true;
            try
            {
                _showSetsOverview = false;
                _viewModel.SelectedSet = set;
                ClearFindResults();

                UpdateGroupButtonsChecked();
            }
            finally
            {
                _refreshing = false;
            }

            RebuildTree();
            RefreshStatus();
        }

        private void GroupButton_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.Clicks == 2 && sender is ToolStripButton button)
            {
                BeginRenameGroup(button);
            }
        }

        private void GroupsStrip_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.F2)
            {
                return;
            }

            var button = _groupsStrip.Items
                .OfType<ToolStripButton>()
                .FirstOrDefault(x => x.Tag is DocumentItem set && ReferenceEquals(set, _viewModel.SelectedSet));

            if (button != null)
            {
                BeginRenameGroup(button);
                e.Handled = true;
            }
        }

        private void BeginRenameGroup(ToolStripButton button)
        {
            if (!(button.Tag is DocumentItem set))
            {
                return;
            }

            EndRenameGroup(commit: true);
            SelectSetFromButton(button);

            var index = _groupsStrip.Items.IndexOf(button);
            if (index < 0)
            {
                return;
            }

            var editor = new TextBox
            {
                Text = set.Name,
                BorderStyle = BorderStyle.FixedSingle,
                Font = _groupsStrip.Font,
                Margin = Padding.Empty
            };

            var textWidth = TextRenderer.MeasureText(editor.Text + "WW", editor.Font).Width;
            var host = new ToolStripControlHost(editor)
            {
                AutoSize = false,
                Width = Math.Max(button.Width + DpiIconSize, Math.Max(90, textWidth)),
                Height = Math.Max(_groupsStrip.Height - 4, editor.PreferredHeight + 2),
                Margin = button.Margin,
                Padding = Padding.Empty,
                Tag = set
            };

            _editingGroupHost = host;
            _editingGroupSet = set;
            _cancelGroupRename = false;

            _groupsStrip.Items.RemoveAt(index);
            _groupsStrip.Items.Insert(index, host);

            editor.KeyDown += GroupRenameEditor_KeyDown;
            editor.LostFocus += GroupRenameEditor_LostFocus;
            editor.SelectAll();
            editor.Focus();
        }

        private void GroupRenameEditor_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                EndRenameGroup(commit: true);
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                _cancelGroupRename = true;
                EndRenameGroup(commit: false);
                e.SuppressKeyPress = true;
            }
        }

        private void GroupRenameEditor_LostFocus(object sender, EventArgs e)
        {
            EndRenameGroup(commit: !_cancelGroupRename);
        }

        private void EndRenameGroup(bool commit)
        {
            var host = _editingGroupHost;
            var set = _editingGroupSet;
            if (host == null)
            {
                return;
            }

            _editingGroupHost = null;
            _editingGroupSet = null;

            var editor = host.Control as TextBox;
            var newName = editor?.Text;
            var index = _groupsStrip.Items.IndexOf(host);

            if (commit && set != null)
            {
                if (!_viewModel.TryRenameSet(set, newName, showErrors: true))
                {
                    // Invalid or duplicate name: keep the old name and leave the UI consistent.
                    _cancelGroupRename = false;
                }
            }

            if (index >= 0)
            {
                _groupsStrip.Items.RemoveAt(index);
            }

            RefreshAll();
            _cancelGroupRename = false;
        }

        private void ViewModel_UndoRedoStateRestored(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => ViewModel_UndoRedoStateRestored(sender, e)));
                return;
            }

            var selectionOwner = _showSetsOverview ? _setsOverviewExpansionOwner : (object)_viewModel.SelectedSet;
            if (selectionOwner != null)
                _selectedItemsByView[selectionOwner] = new HashSet<DocumentItem>(_viewModel.SelectedNodes ?? Enumerable.Empty<DocumentItem>());

            // Do not capture the obsolete tree immediately before rebuilding the restored state.
            _renderedExpansionOwner = null;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            RefreshAll();
            timer.Stop();
            _statusLabel.Text = $"Undo/Redo: {_viewModel.LastUndoRedoDiagnostics}, tree {timer.ElapsedMilliseconds} ms";
        }
        private void ViewModel_TreeChanged(object sender, DocumentTreeChangedEventArgs e)
        {
            if (IsDisposed || e == null) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => ViewModel_TreeChanged(sender, e)));
                return;
            }

            var rootStructureChanged = ReferenceEquals(e.OldParent, _viewModel.Root)
                || ReferenceEquals(e.NewParent, _viewModel.Root);
            var rootNameChanged = e.Kind == DocumentTreeChangeKind.PropertyChanged
                && e.PropertyName == nameof(DocumentItem.Name)
                && e.Item != null && e.Item.IsRootChild;

            if (rootNameChanged)
                BeginInvoke(new Action(RefreshGroupsStrip));

            if (e.Kind == DocumentTreeChangeKind.PropertyChanged && e.PropertyName == nameof(DocumentItem.Name))
            {
                _propertiesPanel.RefreshName(e.Item);
                _experimentalPropertiesPanel.RefreshName(e.Item);
            }

            if (e.Kind == DocumentTreeChangeKind.PropertyChanged &&
                (e.PropertyName == nameof(DocumentItem.CreatedAtUtc) ||
                 e.PropertyName == nameof(DocumentItem.ModifiedAtUtc) ||
                 e.PropertyName == nameof(DocumentItem.LastOpenedAtUtc)))
            {
                _tree.Invalidate();
                _pinTree?.Invalidate();
                _propertiesPanel.RefreshDates(e.Item);
                _experimentalPropertiesPanel.RefreshDates(e.Item);
                var sortColumn = _searchPanel.Results.SortColumn;
                if (((sortColumn == "created" && e.PropertyName == nameof(DocumentItem.CreatedAtUtc)) ||
                     (sortColumn == "modified" && e.PropertyName == nameof(DocumentItem.ModifiedAtUtc)) ||
                     (sortColumn == "lastOpened" && e.PropertyName == nameof(DocumentItem.LastOpenedAtUtc))) &&
                    _findMatches.Any(match => ReferenceEquals(match.Item, e.Item)))
                    ApplyFindSorting();
                else
                {
                    _searchPanel.Results.RefreshItem(e.Item);
                    _popupSearchResults.RefreshItem(e.Item);
                }
                return;
            }

            if (e.Kind != DocumentTreeChangeKind.PropertyChanged)
            {
                if (rootStructureChanged) RefreshGroupsStrip();

                // History, Recent and Pins are updated in the background while the user moves
                // through the Visual Studio editor. Rebuilding an unrelated visible set here
                // also reloads the properties panel and disturbs its editor state/scrolling.
                var oldSet = _viewModel.GetSetContainingNode(e.OldParent ?? e.Item);
                var newSet = _viewModel.GetSetContainingNode(e.NewParent ?? e.Item);
                var affectsRenderedTree = _showSetsOverview
                    || ReferenceEquals(oldSet, _viewModel.SelectedSet)
                    || ReferenceEquals(newSet, _viewModel.SelectedSet)
                    || (rootStructureChanged && oldSet == null && newSet == null);
                if (affectsRenderedTree) RebuildTree();
            }
            RefreshToolbarItems();
        }

        private void RebuildTree(bool preferViewModelSelection = false)
        {
            _recentCurrentSolutionOnly.Visible = !_showSetsOverview && ReferenceEquals(_viewModel.SelectedSet, _viewModel.RecentRoot);
            // Expansion and selection state belong to the displayed tab, not to the TreeView as a whole.
            // Save both states of the view that is currently rendered before rebuilding it.
            if (_renderedExpansionOwner != null)
            {
                CaptureRenderedViewState();
                SaveLocalState();
            }

            var expansionOwner = _showSetsOverview
                ? _setsOverviewExpansionOwner
                : (object)_viewModel.SelectedSet;
            if (preferViewModelSelection && expansionOwner != null)
                _selectedItemsByView[expansionOwner] =
                    new HashSet<DocumentItem>(_viewModel.SelectedNodes);

            var wasRefreshing = _refreshing;
            _refreshing = true;
            _tree.BeginUpdate();
            try
            {
                _treeModel.Nodes.Clear();
                if (_showSetsOverview)
                {
                    foreach (var item in _viewModel.Root.Children)
                    {
                        var node = BookmarkTreeNode.CreateFiltered(item, MatchesFilter);
                        if (node != null)
                            _treeModel.Nodes.Add(node);
                    }
                }
                else if (_viewModel.CurrentNodes != null)
                {
                    foreach (var item in _viewModel.CurrentNodes)
                    {
                        var node = BookmarkTreeNode.CreateFiltered(item, MatchesFilter);
                        if (node != null)
                            _treeModel.Nodes.Add(node);
                    }
                }

                // Nodes are expanded by default. Persist only the exceptions.
                _tree.ExpandAll();
                if (expansionOwner != null && _collapsedItemsByView.TryGetValue(expansionOwner, out var collapsedForView))
                {
                    foreach (var treeNode in EnumerateTreeNodes(_tree.Root))
                    {
                        var item = (treeNode.Tag as BookmarkTreeNode)?.Item;
                        if (item != null && collapsedForView.Contains(item))
                            treeNode.IsExpanded = false;
                    }
                }

                _renderedExpansionOwner = expansionOwner;
            }
            finally
            {
                _tree.EndUpdate();
                _refreshing = wasRefreshing;
            }
            RestoreSelectionForView(expansionOwner);
            _experimentalPropertiesPanel.RefreshPinnedItems();
            LoadPropertiesPanel(GetCurrentItem());
        }

        public System.Threading.Tasks.Task FindBookmarksFromEditorAsync()
        {
            return FindBookmarksInCurrentSetAsync();
        }

        private async System.Threading.Tasks.Task FindBookmarksInCurrentSetAsync()
        {
            var probe = await _viewModel.CreateBookmarkFromActiveDocumentAsync(showErrors: false);
            if (probe == null) return;

            var query = !string.IsNullOrWhiteSpace(probe.Symbol)
                ? probe.Symbol.Trim()
                : !string.IsNullOrWhiteSpace(probe.Path)
                    ? probe.Path.Trim()
                    : probe.Name?.Trim();

            if (string.IsNullOrWhiteSpace(query)) return;

            _searchPanel.EnsureSymbolsAndPathsEnabled();
            if (string.Equals(_searchTextBox.Text, query, StringComparison.Ordinal))
                RunTextSearch(query, showPopup: true);
            else
                _searchTextBox.Text = query;
            ShowSearchPopup();
            _searchTextBox.Focus();
            _searchTextBox.SelectAll();
        }
        private void SearchTextBoxDragEnter(object sender, DragEventArgs e)
        {
            e.Effect = BookmarkSearchPanel.TryGetDroppedQuery(e.Data, out _) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void SearchTextBoxDragDrop(object sender, DragEventArgs e)
        {
            if (!BookmarkSearchPanel.TryGetDroppedQuery(e.Data, out var value)) return;
            _searchTextBox.Text = value;
            _searchTextBox.Focus();
            _searchTextBox.SelectAll();
        }
        private void RunTextSearch(string text, bool showPopup)
        {
            if (_syncingSearchUi) return;

            _syncingSearchUi = true;
            try { _searchPanel.Query = text; }
            finally { _syncingSearchUi = false; }

            RunSearch(_searchPanel.CreateRequest(), showPopup);
        }

        private void RunSearch(BookmarkSearchRequest request, bool showPopup)
        {
            _findMatches = _bookmarkSearchService.Search(request, _viewModel.Sets, _viewModel.SelectedSet);
            _findIndex = -1;
            ApplyFindSorting();

            if (showPopup && !string.IsNullOrWhiteSpace(request.Query))
                ShowSearchPopup();
            else if (string.IsNullOrWhiteSpace(request.Query))
                _searchDropDown.Close();
        }

        private void ApplyFindSorting()
        {
            var selected = _findIndex >= 0 && _findIndex < _findResults.Count ? _findResults[_findIndex] : null;
            _findResults.Clear();
            _findResults.AddRange(_searchPanel.Results.OrderResults(_findMatches));
            _findIndex = selected == null ? -1 : _findResults.IndexOf(selected);
            if (_findIndex < 0 && _findResults.Count > 0) _findIndex = 0;
            UpdateSearchViews();
        }

        private void ShowSearchPopup(bool focusResults = false)
        {
            UpdateSearchViews();
            if (!_searchDropDown.Visible)
                _searchDropDown.Show(_toolStrip, new Point(_searchTextBox.Bounds.Left, _searchTextBox.Bounds.Bottom));
            if (focusResults) _popupSearchResults.FocusResults();
        }

        private void ShowAllSearchResults()
        {
            _searchDropDown.Close();
            SetPropertiesPanelVisible(true);
            _experimentalPropertiesPanel.ShowSearchTab();
            _searchPanel.Results.FocusResults();
        }

        private void UpdateSearchSelection(bool ensureVisible)
        {
            _popupSearchResults.SelectResult(_findIndex, ensureVisible);
            _searchPanel.Results.SelectResult(_findIndex, ensureVisible);
            UpdateFindCounter();
        }
        private void UpdateSearchViews()
        {
            _popupSearchResults.SetResults(_findResults, _findIndex, 100);
            _searchPanel.Results.SetResults(_findResults, _findIndex);
            UpdateFindCounter();
        }

        private void MoveFindSelection(int delta)
        {
            if (_findResults.Count == 0)
            {
                UpdateFindCounter();
                return;
            }

            _findIndex = (_findIndex + delta) % _findResults.Count;
            if (_findIndex < 0)
                _findIndex += _findResults.Count;

            SelectFindResult();
            UpdateSearchSelection(ensureVisible: true);
        }

        private void SelectFindResult()
        {
            if (_findIndex < 0 || _findIndex >= _findResults.Count)
                return;

            var result = _findResults[_findIndex];
            var item = result.Item;
            if (item == null) return;
            _selectionTree = _tree;

            var group = result.Group ?? _viewModel.GetSetContainingNode(item);
            if (group != null && (!ReferenceEquals(_viewModel.SelectedSet, group) || _showSetsOverview))
            {
                _showSetsOverview = false;
                _viewModel.SelectedSet = group;
                UpdateGroupButtonsChecked();
                RebuildTree();
            }

            _viewModel.SetSelectedNodes(new[] { item });
            SyncSelectionFromViewModel();
            LoadPropertiesPanel(item);

            if (result.Field == BookmarkSearchField.Content)
            {
                var handledExternally = CommentSearchMatchRequested?.Invoke(item, result.MatchStart, result.MatchLength, result.OccurrenceIndex) == true;
                if (!handledExternally)
                    _experimentalPropertiesPanel.ShowCommentSearchResult(result.MatchStart, result.MatchLength, result.OccurrenceIndex);
            }
        }
        private void ClearFindResults()
        {
            _findMatches = Array.Empty<BookmarkSearchResult>();
            _findResults.Clear();
            _findIndex = -1;
            UpdateSearchViews();
        }

        private void UpdateFindCounter()
        {
            var current = _findResults.Count == 0 || _findIndex < 0 ? 0 : _findIndex + 1;
            _findCounterLabel.Text = $"{current}:{_findResults.Count}";
            var enabled = _findResults.Count > 0;
            _findPreviousButton.Enabled = enabled;
            _findNextButton.Enabled = enabled;
        }
        private void RefreshStatus() => _statusLabel.Text = _viewModel.StorageText ?? string.Empty;

        private async void SyncSelectionFromTree(TreeViewAdv tree = null)
        {
            if (_refreshing || _selectingFromFind) return;
            tree = tree ?? _tree;
            _selectionTree = tree;

            // До смены элемента фиксируем обычные свойства прежнего элемента.
            // Jodit сохраняет заметку собственным контуром при событии смены выбора.
            await SaveExperimentalPropertiesAsync();
            if (!ReferenceEquals(tree, _selectionTree)) return;

            var pendingPropertyChange = _classicProperties.GetPendingChangeDescription();
            if (pendingPropertyChange != null) _viewModel.CaptureUndoState(pendingPropertyChange);
            var classicChanged = _classicProperties.ApplyToCurrentItem();
            if (classicChanged) _viewModel.MarkBookmarkModified(_classicProperties.CurrentItem);
            var propertiesChanged = classicChanged;
            if (propertiesChanged)
            {
                _ = _viewModel.SaveAsync();
            }

            var items = tree.SelectedNodes.Select(n => (n.Tag as BookmarkTreeNode)?.Item).Where(x => x != null).ToList();
            var isMainTree = ReferenceEquals(tree, _tree);
            var selectionOwner = !isMainTree ? null :
                (_showSetsOverview ? _setsOverviewExpansionOwner : (object)_viewModel.SelectedSet);
            if (selectionOwner != null)
            {
                _selectedItemsByView[selectionOwner] = new HashSet<DocumentItem>(items);
                SaveLocalState();
            }

            if (isMainTree && _showSetsOverview)
            {
                var selected = items.FirstOrDefault();
                var rootFolder = selected == null ? null : _viewModel.GetSetContainingNode(selected);
                if (rootFolder != null && !ReferenceEquals(_viewModel.SelectedSet, rootFolder))
                {
                    _viewModel.SelectedSet = rootFolder;
                    UpdateGroupButtonsChecked();
                }
            }

            _viewModel.SetSelectedNodes(items);
            LoadPropertiesPanel(items.FirstOrDefault());
        }

        private async Task SaveExperimentalPropertiesAsync()
        {
            if (_disposingProperties) return;
            await _commentSaveGate.WaitAsync();
            try
            {
                var target = _experimentalPropertiesPanel.CurrentItem;
                if (target == null) return;

                var description = _experimentalPropertiesPanel.GetPendingChangeDescription();
                if (description != null)
                    _viewModel.CaptureUndoState(description, new[] { target });

                if (!ReferenceEquals(target, _experimentalPropertiesPanel.CurrentItem) ||
                    !_experimentalPropertiesPanel.ApplyToCurrentItem()) return;
                _viewModel.MarkBookmarkModified(target);
                await _viewModel.SaveAsync();
                RebuildTree();
                RefreshStatus();
            }
            catch (ObjectDisposedException) when (_disposingProperties)
            {
            }
            catch (Exception exception)
            {
                DocSetsLog.Current.Error("Заметки", "Не удалось сохранить заметку.", exception);
            }
            finally
            {
                _commentSaveGate.Release();
            }
        }

        private void LoadPropertiesPanel(DocumentItem item)
        {
            _propertiesSaveTimer.Stop();
            _experimentalPropertiesSaveTimer.Stop();
            CancelPreview(ref _previewCancellation);
            CancelPreview(ref _experimentalPreviewCancellation);
            var selectedCount = _tree.SelectedNodes.Count;
            var targets = GetSelectedPropertyTargets(item);
            var target = _viewModel.ResolvePin(item) ?? targets.FirstOrDefault();
            var allPinned = targets.Count > 0 && targets.All(_viewModel.IsPinned);
            var anyPinned = targets.Any(_viewModel.IsPinned);
            var canPin = targets.Count > 0 && targets.All(_viewModel.CanSetPinned);
            BookmarkColor? commonColor = null;
            if (targets.Count > 0 && targets.All(candidate => candidate.Color == targets[0].Color))
            {
                commonColor = targets[0].Color;
            }

            _classicProperties.LoadSelection(
                target,
                selectedCount > 1,
                allPinned,
                anyPinned,
                commonColor,
                canPin);
            _experimentalPropertiesPanel.LoadSelection(
                target,
                selectedCount > 1,
                allPinned,
                anyPinned,
                commonColor,
                canPin);
            CurrentCommentItemChanged?.Invoke(target);
        }

        private async Task RefreshLivePreviewAsync()
        {
            if (!_classicProperties.IsActive) return;
            if (_disposingProperties) return;
            var current = _classicProperties.CurrentItem;
            CancelPreview(ref _previewCancellation);
            var cancellation = new CancellationTokenSource();
            _previewCancellation = cancellation;
            _propertiesPanel.ShowLivePreviewLoading();

            try
            {
                var preview = await _viewModel.GetLivePreviewAsync(current, cancellation.Token);
                if (!cancellation.IsCancellationRequested && ReferenceEquals(current, _classicProperties.CurrentItem))
                {
                    _propertiesPanel.ShowLivePreview(preview);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException) when (_disposingProperties)
            {
            }
            finally
            {
                Interlocked.CompareExchange(ref _previewCancellation, null, cancellation);
                cancellation.Dispose();
            }
        }

        private async Task RefreshExperimentalLivePreviewAsync()
        {
            if (_disposingProperties) return;
            var current = _experimentalPropertiesPanel.CurrentItem;
            CancelPreview(ref _experimentalPreviewCancellation);
            var cancellation = new CancellationTokenSource();
            _experimentalPreviewCancellation = cancellation;
            _experimentalPropertiesPanel.ShowLivePreviewLoading();

            try
            {
                var preview = await _viewModel.GetLivePreviewAsync(current, cancellation.Token);
                if (!cancellation.IsCancellationRequested && ReferenceEquals(current, _experimentalPropertiesPanel.CurrentItem))
                {
                    _experimentalPropertiesPanel.ShowLivePreview(preview);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException) when (_disposingProperties)
            {
            }
            finally
            {
                Interlocked.CompareExchange(ref _experimentalPreviewCancellation, null, cancellation);
                cancellation.Dispose();
            }
        }

        private static void CancelPreview(ref CancellationTokenSource source)
        {
            var cancellation = Interlocked.Exchange(ref source, null);
            if (cancellation == null) return;

            try
            {
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private List<DocumentItem> GetSelectedPropertyTargets(DocumentItem fallback)
        {
            var selected = _tree.SelectedNodes
                .Select(node => (node.Tag as BookmarkTreeNode)?.Item)
                .Where(item => item != null)
                .ToList();
            if (selected.Count == 0 && fallback != null)
            {
                selected.Add(fallback);
            }

            return selected
                .Select(_viewModel.ResolvePin)
                .Where(item => item != null)
                .Distinct()
                .ToList();
        }

        private void GoToPinOriginal(DocumentItem pin)
        {
            if (pin?.IsPinItem != true)
            {
                return;
            }

            var target = _viewModel.ResolvePin(pin);
            if (target == null)
            {
                return;
            }

            _selectionTree = _tree;
            var set = _viewModel.GetSetContainingNode(target);
            if (set != null && (!ReferenceEquals(_viewModel.SelectedSet, set) || _showSetsOverview))
            {
                _showSetsOverview = false;
                _viewModel.SelectedSet = set;
                UpdateGroupButtonsChecked();
                RebuildTree();
            }

            _viewModel.SetSelectedNodes(new[] { target });
            SyncSelectionFromViewModel();
            LoadPropertiesPanel(target);
        }

        private void AddPropertiesPanelButton()
        {
            _togglePropertiesButton.CheckOnClick = true;
            _togglePropertiesButton.Checked = true;
            _togglePropertiesButton.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
            _togglePropertiesButton.Image = IconProvider.Get(AppIcon.Properties, DpiIconSize);
            _togglePropertiesButton.ToolTipText = "Показать или скрыть панель свойств";
            _togglePropertiesButton.Click += (_, __) => SetPropertiesPanelVisible(_togglePropertiesButton.Checked);
            _toolStrip.Items.Add(_togglePropertiesButton);
        }

        private void AddPanelsButton()
        {
            _panelsButton.DisplayStyle = ToolStripItemDisplayStyle.Text;
            _panelsButton.ToolTipText = "Показать, скрыть или сбросить расположение панелей";
            _panelsButton.DropDownOpening += (_, __) =>
            {
                _experimentalPropertiesPanel.PopulatePanelsMenu(
                    _panelsButton.DropDownItems,
                    () => SetPropertiesPanelVisible(true));
            };
            _toolStrip.Items.Add(_panelsButton);
        }

        private void SetPropertiesPanelVisible(bool visible)
        {
            if (_externalDocking)
            {
                ExternalPanelActivationRequested?.Invoke(DocSetsPanelIds.Properties);
                return;
            }

            _propertiesVisible = visible;
            _contentSplit.Panel2Collapsed = !visible;
            _togglePropertiesButton.Checked = visible;
            if (_localStateRestored) SaveLocalState();
            if (visible)
            {
                RestoreSplitterPosition();
                LoadPropertiesPanel(GetCurrentItem());
            }
        }

        private void RestoreSelectionForView(object selectionOwner)
        {
            if (selectionOwner == null || !_selectedItemsByView.TryGetValue(selectionOwner, out var selectedItems))
            {
                SyncSelectionFromViewModel();
                return;
            }

            _selectingFromFind = true;
            try
            {
                _tree.ClearSelection();
                TreeNodeAdv firstSelected = null;

                foreach (var node in EnumerateTreeNodes(_tree.Root))
                {
                    var item = (node.Tag as BookmarkTreeNode)?.Item;
                    if (item == null)
                        continue;

                    if (!selectedItems.Contains(item))
                        continue;

                    node.IsSelected = true;
                    if (firstSelected == null)
                        firstSelected = node;
                }

                if (firstSelected != null)
                {
                    _tree.SelectedNode = firstSelected;
                    _tree.EnsureVisible(firstSelected);
                }

                if (!ReferenceEquals(_selectionTree, _pinTree) &&
                    !ReferenceEquals(selectionOwner, _setsOverviewExpansionOwner))
                    _viewModel.SetSelectedNodes(selectedItems);

                _tree.Invalidate();
            }
            finally
            {
                _selectingFromFind = false;
            }
        }

        private void SyncSelectionFromViewModel()
        {
            _selectingFromFind = true;
            try
            {
                _tree.ClearSelection();
                var selected = new HashSet<DocumentItem>(_viewModel.SelectedNodes);
                TreeNodeAdv firstSelected = null;

                foreach (var node in EnumerateTreeNodes(_tree.Root))
                {
                    if ((node.Tag as BookmarkTreeNode)?.Item is DocumentItem item && selected.Contains(item))
                    {
                        node.IsSelected = true;
                        if (firstSelected == null)
                        {
                            firstSelected = node;
                        }
                    }
                }

                if (firstSelected != null)
                {
                    _tree.SelectedNode = firstSelected;
                    _tree.EnsureVisible(firstSelected);
                }

                _tree.Invalidate();
            }
            finally
            {
                _selectingFromFind = false;
            }
        }

        private IEnumerable<TreeNodeAdv> EnumerateTreeNodes(TreeNodeAdv root)
        {
            foreach (TreeNodeAdv child in root.Children)
            {
                yield return child;
                foreach (var nested in EnumerateTreeNodes(child)) yield return nested;
            }
        }

        private DocumentItem GetCurrentItem()
        {
            var tree = _selectionTree ?? _tree;
            var node = ReferenceEquals(tree, _pinTree) ? tree.SelectedNode : tree.CurrentNode;
            var current = node?.Tag as BookmarkTreeNode;
            return current?.Item ?? _viewModel.SelectedNode;
        }

        private void Execute(WpfCommand command, object parameter)
        {
            if (command == null || !command.CanExecute(parameter)) return;
            command.Execute(parameter);
            RebuildTree();
            RefreshAll();
        }

        private bool CanExecuteNodeCommand(WpfCommand command, object parameter)
        {
            if (ReferenceEquals(_selectionTree, _pinTree) &&
                (command == _viewModel.AddBookmarkCommand || command == _viewModel.AddFolderCommand ||
                 command == _viewModel.AddChildFolderCommand || command == _viewModel.PasteNodesCommand ||
                 command == _viewModel.PasteNodesFromJsonCommand)) return false;
            return command.CanExecute(parameter);
        }

        private void SetTreeActivationMode(TreeActivationMode mode)
        {
            if (_treeActivationMode == mode)
            {
                UpdateActivationModeButtons();
                return;
            }

            UnwireTreeActivationBehavior();
            _treeActivationMode = mode;
            _viewModel.SolutionState.ActivationMode = mode.ToString();
            _viewModel.SaveSolutionState();
            WireTreeActivationBehavior();
            UpdateActivationModeButtons();
        }

        private void WireTreeActivationBehavior()
        {
            foreach (var tree in new[] { _tree, _pinTree }.Where(tree => tree != null))
            {
                UnwireTreeActivationBehavior(tree);
                if (_treeActivationMode == TreeActivationMode.ClickOpenDoubleClickProperties)
                {
                    tree.NodeMouseClick += Tree_NodeMouseClick_OpenBookmark;
                    tree.NodeMouseDoubleClick += Tree_NodeMouseDoubleClick_ShowProperties;
                }
                else
                {
                    tree.NodeMouseDoubleClick += Tree_NodeMouseDoubleClick_OpenBookmark;
                }
            }
            UpdateActivationModeButtons();
        }

        private void UnwireTreeActivationBehavior()
        {
            UnwireTreeActivationBehavior(_tree);
            if (_pinTree != null) UnwireTreeActivationBehavior(_pinTree);
        }

        private void UnwireTreeActivationBehavior(TreeViewAdv tree)
        {
            tree.NodeMouseClick -= Tree_NodeMouseClick_OpenBookmark;
            tree.NodeMouseDoubleClick -= Tree_NodeMouseDoubleClick_OpenBookmark;
            tree.NodeMouseDoubleClick -= Tree_NodeMouseDoubleClick_ShowProperties;
        }

        private void SelectSet(DocumentItem set)
        {
            var button = FindGroupButton(set);
            if (button != null)
                SelectSetFromButton(button);
        }

        private void Tree_NodeMouseClick_OpenBookmark(object sender, TreeNodeAdvMouseEventArgs e)
        {
            var item = GetBookmarkFromMouseEvent(e);
            if (item == null || item.Type == BookmarkType.Empty)
            {
                return;
            }

            Execute(_viewModel.OpenBookmarkCommand, item);
        }

        private void Tree_NodeMouseDoubleClick_OpenBookmark(object sender, TreeNodeAdvMouseEventArgs e)
        {
            var item = GetBookmarkFromMouseEvent(e);
            if (item?.IsImportSession == true)
            {
                ImportSessionCommandRequested?.Invoke(this,
                    new ImportSessionCommandEventArgs(ImportSessionCommand.Open, item.ImportSessionId));
                return;
            }
            if (_showSetsOverview && item != null && item.NodeType == NodeType.Folder && item.IsRootChild)
            {
                SelectSet(item);
                return;
            }
            if (item == null || item.Type == BookmarkType.Empty)
            {
                return;
            }

            Execute(_viewModel.OpenBookmarkCommand, item);
        }

        private void Tree_NodeMouseDoubleClick_ShowProperties(object sender, TreeNodeAdvMouseEventArgs e)
        {
            var item = GetBookmarkFromMouseEvent(e);
            if (item == null)
            {
                return;
            }

            ShowBookmarkProperties(item);
        }

        private static DocumentItem GetBookmarkFromMouseEvent(TreeNodeAdvMouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || e.Node == null)
            {
                return null;
            }

            return (e.Node.Tag as BookmarkTreeNode)?.Item;
        }

        private void Tree_MouseUp(object sender, MouseEventArgs e)
        {
            var tree = (TreeViewAdv)sender;
            if (e.Button == MouseButtons.Left && (_treeMouseSelectionPending ||
                (!ReferenceEquals(_selectionTree, tree) && tree.GetNodeAt(e.Location) != null)))
            {
                _treeMouseSelectionPending = false;
                _treeSelectionBeforeMouseGesture = null;
                SyncSelectionFromTree(tree);
                return;
            }
            if (e.Button != MouseButtons.Right)
            {
                return;
            }

            if (tree.UseColumns && e.Y <= tree.ColumnHeaderHeight)
            {
                ShowHeaderMenu(tree, e.Location);
                return;
            }

            var node = tree.GetNodeAt(e.Location);
            if (node != null && !node.IsSelected)
            {
                tree.ClearSelection();
                node.IsSelected = true;
                tree.SelectedNode = node;
                //_tree.CurrentNode = node;
                SyncSelectionFromTree(tree);
            }

            var contextItem = (node?.Tag as BookmarkTreeNode)?.Item;
            if (ReferenceEquals(tree, _tree) && _showSetsOverview &&
                (contextItem == null || (contextItem.NodeType == NodeType.Folder && contextItem.IsRootChild)))
            {
                _groupMenu.Tag = contextItem;
                _groupMenu.Show(tree, e.Location);
            }
            else
            {
                _nodeMenu.Show(tree, e.Location);
            }
        }

        private async void Tree_DragDrop(object sender, DragEventArgs e)
        {
            var tree = (TreeViewAdv)sender;
            if (e.Data?.GetDataPresent(DockWorkspaceControl.DockPanelDragFormat) == true)
            {
                e.Effect = DragDropEffects.None;
                return;
            }
            var target = (tree.DropPosition.Node?.Tag as BookmarkTreeNode)?.Item;
            if (ReferenceEquals(tree, _pinTree))
            {
                e.Effect = DragDropEffects.None;
                return;
            }
            var position = ConvertDropPosition(tree.DropPosition.Position);
            var copy = IsCopyDrag(e);
            var fullTree = ReferenceEquals(tree, _tree) && _showSetsOverview;

            if (copy)
            {
                if (_viewModel.CanCopySelectedNodesTo(target, position, fullTree))
                {
                    await _viewModel.CopySelectedNodesToAsync(target, position, fullTree);
                }
            }
            else if (_viewModel.CanMoveSelectedNodesTo(target, position, fullTree))
            {
                await _viewModel.MoveSelectedNodesToAsync(target, position, fullTree);
            }

            RebuildTree();
            RefreshGroupsStrip();
            RefreshStatus();
        }

        private void BeginTreeDrag(TreeViewAdv tree, TreeNodeAdv[] draggedNodes)
        {
            var nodes = draggedNodes?.Where(x => x != null).ToArray() ?? Array.Empty<TreeNodeAdv>();
            if (nodes.Length == 0) return;

            var previousSelection = _treeSelectionBeforeMouseGesture ??
                (_viewModel.SelectedNodes?.Where(x => x != null).ToList() ?? new List<DocumentItem>());
            var draggedItems = nodes.Select(x => (x.Tag as BookmarkTreeNode)?.Item).Where(x => x != null).ToList();
            _treeMouseSelectionPending = false;
            _viewModel.SetSelectedNodes(draggedItems);

            DataObject data;
            if (nodes.Length == 1)
            {
                var raw = (nodes[0].Tag as BookmarkTreeNode)?.Item;
                var target = _viewModel.ResolvePin(raw) ?? raw;
                data = target == null ? new DataObject() : DocumentLinkService.CreateDataObject(new DocumentLink
                {
                    Kind = DocumentLinkKind.Bookmark, Caption = target.Name, Target = target.Id
                });
            }
            else data = new DataObject();
            data.SetData(typeof(TreeNodeAdv[]), nodes);

            var effect = tree.DoDragDrop(data, DragDropEffects.Move | DragDropEffects.Copy);
            _treeSelectionBeforeMouseGesture = null;
            if (effect == DragDropEffects.Move)
            {
                SyncSelectionFromTree(tree);
                return;
            }

            _viewModel.SetSelectedNodes(previousSelection);
            SyncSelectionFromViewModel();
        }

        private void Tree_DragOver(object sender, DragEventArgs e)
        {
            var tree = (TreeViewAdv)sender;
            if (e.Data?.GetDataPresent(DockWorkspaceControl.DockPanelDragFormat) == true)
            {
                e.Effect = DragDropEffects.None;
                return;
            }
            var target = (tree.DropPosition.Node?.Tag as BookmarkTreeNode)?.Item;
            if (ReferenceEquals(tree, _pinTree))
            {
                e.Effect = DragDropEffects.None;
                return;
            }
            var position = ConvertDropPosition(tree.DropPosition.Position);
            var copy = IsCopyDrag(e);
            var fullTree = ReferenceEquals(tree, _tree) && _showSetsOverview;
            var valid = copy
                ? _viewModel.CanCopySelectedNodesTo(target, position, fullTree)
                : _viewModel.CanMoveSelectedNodesTo(target, position, fullTree);

            e.Effect = valid
                ? (copy ? DragDropEffects.Copy : DragDropEffects.Move)
                : DragDropEffects.None;
        }

        private static bool IsCopyDrag(DragEventArgs e)
        {
            const int controlKeyState = 8;
            return (e.KeyState & controlKeyState) != 0;
        }

        private static DocSets.DropPosition ConvertDropPosition(NodePosition position)
        {
            switch (position)
            {
                case NodePosition.Before: return DocSets.DropPosition.Before;
                case NodePosition.After: return DocSets.DropPosition.After;
                default: return DocSets.DropPosition.Inside;
            }
        }

        private void Tree_KeyDown(object sender, KeyEventArgs e)
        {
            var tree = (TreeViewAdv)sender;
            if (!ReferenceEquals(tree, _selectionTree)) SyncSelectionFromTree(tree);
            if (e.Control && e.KeyCode == Keys.Z)
            {
                _ = _viewModel.UndoManyAsync(1);
                e.Handled = true;
                return;
            }
            if (e.Control && (e.KeyCode == Keys.Y || (e.Shift && e.KeyCode == Keys.Z)))
            {
                _ = _viewModel.RedoManyAsync(1);
                e.Handled = true;
                return;
            }

            if (ReferenceEquals(tree, _tree) && _showSetsOverview)
            {
                var item = GetCurrentItem();
                if (e.KeyCode == Keys.Enter)
                {
                    if (item != null && item.NodeType == NodeType.Folder && item.IsRootChild) SelectSet(item);
                    else if (item != null && item.Type != BookmarkType.Empty) Execute(_viewModel.OpenBookmarkCommand, item);
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.F2)
                {
                    if (item != null && item.IsRootChild) _nameNode?.BeginEdit();
                    else Execute(_viewModel.RenameNodeCommand, item);
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Delete)
                {
                    if (item?.IsImportSession == true)
                        ImportSessionCommandRequested?.Invoke(this,
                            new ImportSessionCommandEventArgs(ImportSessionCommand.Delete,
                                item.ImportSessionId));
                    else if (item != null && item.IsRootChild) _viewModel.DeleteSetCommand.Execute(null);
                    else Execute(_viewModel.DeleteNodeCommand, item);
                    _showSetsOverview = true;
                    RefreshAll();
                    e.Handled = true;
                }
                else if (e.Control && (e.KeyCode == Keys.C || e.KeyCode == Keys.Insert))
                {
                    Execute(_viewModel.CopySelectedNodesCommand, item);
                    e.Handled = true;
                }
                else if ((e.Control && e.KeyCode == Keys.V) || (e.Shift && e.KeyCode == Keys.Insert))
                {
                    Execute(_viewModel.PasteNodesCommand, item);
                    e.Handled = true;
                }
                return;
            }

            if (e.Control && (e.KeyCode == Keys.C || e.KeyCode == Keys.Insert)) { Execute(_viewModel.CopySelectedNodesCommand, GetCurrentItem()); e.Handled = true; }
            else if ((e.Control && e.KeyCode == Keys.V) || (e.Shift && e.KeyCode == Keys.Insert))
            {
                if (!ReferenceEquals(tree, _pinTree))
                    Execute(_viewModel.PasteNodesCommand, GetCurrentItem());
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Delete)
            {
                var item = GetCurrentItem();
                if (item?.IsImportSession == true)
                    ImportSessionCommandRequested?.Invoke(this,
                        new ImportSessionCommandEventArgs(ImportSessionCommand.Delete,
                            item.ImportSessionId));
                else Execute(_viewModel.DeleteNodeCommand, item);
                e.Handled = true;
            }
            else if (e.Alt && e.KeyCode == Keys.Enter) { ShowBookmarkProperties(GetCurrentItem()); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter) { Execute(_viewModel.OpenBookmarkCommand, GetCurrentItem()); e.Handled = true; }
        }


        private enum TreeActivationMode
        {
            ClassicDoubleClickOpen,
            ClickOpenDoubleClickProperties
        }

        private sealed class BookmarkToolTipProvider : IToolTipProvider
        {
            public string GetToolTip(TreeNodeAdv node, NodeControl nodeControl)
            {
                var item = (node?.Tag as BookmarkTreeNode)?.Item;
                return BookmarkToolTipFormatter.Format(item);
            }
        }

        private sealed class ColumnSpec
        {
            public ColumnSpec(string key, string header, int defaultWidth, bool defaultVisible = true)
            {
                Key = key;
                Header = header;
                DefaultWidth = defaultWidth;
                DefaultVisible = defaultVisible;
            }

            public string Key { get; }
            public string Header { get; }
            public int DefaultWidth { get; }
            public bool DefaultVisible { get; }
        }

        private readonly Dictionary<float, Font> boldFonts = new Dictionary<float, Font>();

        private readonly Font _consolasFont = new Font("Consolas", 10f, FontStyle.Regular);

        private void ColorNode_DrawText(object sender, DrawTextEventArgs e)
        {
            var node = e.Node?.Tag as BookmarkTreeNode;
            if (node == null || node.Item.Color == BookmarkColor.None)
            {
                e.Text = string.Empty;
                return;
            }

            e.TextColor = GetBookmarkColor(node.Item.Color);
        }


        private void NameNode_LabelChanged(object sender, LabelEventArgs e)
        {
            if (!(e.Subject is BookmarkTreeNode treeNode))
            {
                return;
            }

            var set = treeNode.Item;
            if (!_showSetsOverview || !set.IsRootChild || set.NodeType != NodeType.Folder)
            {
                _viewModel.MarkBookmarkModified(set);
                return;
            }

            if (!_viewModel.TryRenameSet(set, e.NewLabel, showErrors: true))
            {
                treeNode.Name = e.OldLabel;
                return;
            }

            // ApplyChanges is called while the inline editor is still being closed.
            // Refresh on the next UI turn so the tab caption and combo are rebuilt safely.
            BeginInvoke(new Action(() =>
            {
                _showSetsOverview = true;
                RefreshAll();
            }));
        }

        private void NameTextBox_DrawText(object sender, DrawTextEventArgs e)
        {
            var item = e.Node?.Tag as BookmarkTreeNode;
            if (item == null)
            {
                return;
            }

            if (item.Item.NodeType == NodeType.Folder)
            {
                e.Font = GetBoldFont(e.Font);
            }
            else
            {
                e.Font = _consolasFont;
            }
        }

        private Font GetBoldFont(Font baseFont)
        {
            var key = baseFont.Size;

            if (!boldFonts.TryGetValue(key, out var font))
            {
                font = new Font(
                    baseFont.FontFamily,
                    baseFont.Size,
                    baseFont.Style | FontStyle.Bold,
                    baseFont.Unit,
                    baseFont.GdiCharSet,
                    baseFont.GdiVerticalFont);

                boldFonts[key] = font;
            }

            return font;
        }
    }
}
