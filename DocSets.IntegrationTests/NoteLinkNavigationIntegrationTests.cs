using Aga.Controls.Tree;
using Aga.Controls.Tree.NodeControls;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DocSets.Tests
{
    internal static class NoteLinkNavigationIntegrationTests
    {
        internal static async Task RunAsync(string root)
        {
            var host = new TestHost(new SolutionContext(true, "LinkTest", root, Path.Combine(root, "LinkTest.sln")));
            var workspace = new DocSetWorkspaceService(host);
            var model = new DocSetsViewModel(workspace, host, host, host, host, host, host, host);
            Assert.True(await model.CreateDocSetAsync(Path.Combine(root, "Links.DocSets"), "Links"));
            var sourceGroup = model.SelectedSet;
            var separateGroup = new DocumentItem { Id = "other", Name = "Другой набор", NodeType = NodeType.Folder };
            model.Sets.Add(separateGroup);

            var source = CreateNote("source", BookmarkType.Empty,
                "<p><a href=\"https://docsets.local/bookmark/symbol-note\">К заметке символа</a></p>");
            var symbolNote = CreateNote("symbol-note", BookmarkType.Symbol,
                "<p>Заметка символа</p><p><a href=\"bookmark:file-note#section\">К фрагменту</a></p>");
            var fileNote = CreateNote("file-note", BookmarkType.File,
                "<p>Заметка файла</p><p><span id=\"section\">Целевой фрагмент</span></p>" +
                "<p><a href=\"file:backend|sample.cs\">Открыть файл</a></p>" +
                "<p><strong>Sample</strong>.<em>Run</em></p>" +
                "<p><strong>Sample</strong>.Run&lt;T&gt;</p><p>Sample.<b>Run</b>(int);</p>" +
                "<p><b>Sample</b>.Missing</p>");
            await model.AddPreparedBookmarkAsync(source, sourceGroup, null);
            Assert.True(source.CreatedAtUtc.HasValue);
            Assert.Equal(source.CreatedAtUtc, source.ModifiedAtUtc);
            Assert.True(!source.LastOpenedAtUtc.HasValue);
            separateGroup.Children.Add(symbolNote);
            separateGroup.Children.Add(fileNote);
            model.SetSelectedNodes(new[] { source });
            var undoCount = model.UndoOperations.Count;

            using (var form = new Form { Width = 700, Height = 500, ShowInTaskbar = false })
            using (var editor = new JoditCommentControl(Path.Combine(root, "NoteLinkWebView")))
            using (var window = new NoteWindow(editor))
            {
                form.Controls.Add(window);
                form.Show();
                await window.AttachAsync(model, null, source);
                await WaitAsync(async () => editor.IsReady &&
                    (await editor.GetCurrentCommentAsync()).Contains("К заметке символа"));
                Assert.False((await editor.GetFirstLinkFontFamilyAsync()).Contains("monospace"));
                Assert.True(source.LastOpenedAtUtc.HasValue);
                Assert.Equal(source.CreatedAtUtc, source.ModifiedAtUtc);

                await editor.SimulateFirstLinkClickAsync();
                await WaitAsync(async () => ReferenceEquals(model.SelectedNode, symbolNote) &&
                    (await editor.GetCurrentCommentAsync()).Contains("Заметка символа"));
                Assert.True(ReferenceEquals(model.SelectedSet, separateGroup));

                await editor.SimulateFirstLinkClickAsync();
                await WaitAsync(async () => ReferenceEquals(model.SelectedNode, fileNote) &&
                    await editor.GetSelectedTextAsync() == "Целевой фрагмент");
                Assert.Equal(0, host.OpenedCode);
                Assert.True(symbolNote.LastOpenedAtUtc.HasValue && fileNote.LastOpenedAtUtc.HasValue);
                Assert.True(!fileNote.CreatedAtUtc.HasValue && !fileNote.ModifiedAtUtc.HasValue);
                Assert.Equal(undoCount, model.UndoOperations.Count);
                Assert.True(model.SelectNoteById("missing-note") == null);
                Assert.True(ReferenceEquals(model.SelectedNode, fileNote));

                await editor.SimulateFirstLinkClickAsync();
                await WaitAsync(() => Task.FromResult(host.OpenedFile != null));
                Assert.Equal("sample.cs", host.OpenedFile.Path);
                Assert.Equal("backend", host.OpenedFile.SourceId);
                Assert.Equal(0, host.OpenedCode);

                await editor.SimulateNoteCodeKeyAsync(true);
                try { await WaitAsync(async () => await editor.GetNoteCodeHighlightCountAsync() == 3); }
                catch (TimeoutException exception)
                {
                    throw new InvalidOperationException(await editor.GetNoteCodeTestStateAsync(), exception);
                }
                await editor.SimulateNoteCodeKeyAsync(false);
                Assert.Equal(0, await editor.GetNoteCodeHighlightCountAsync());
                await editor.SimulateNoteCodeKeyAsync(true);
                await WaitAsync(async () => await editor.GetNoteCodeHighlightCountAsync() == 3);
                var click = await editor.SimulateNoteCodeClickAsync("Sample.Run");
                try { await WaitAsync(() => Task.FromResult(host.OpenedNoteSymbol == "Sample.Run")); }
                catch (TimeoutException exception) { throw new InvalidOperationException(click, exception); }

                await editor.SimulateNoteCodeKeyAsync(true);
                await WaitAsync(async () => await editor.GetNoteCodeHighlightCountAsync() == 3);
                await editor.SimulateNoteCodeClickAsync("Sample.Run<T>");
                await WaitAsync(() => Task.FromResult(host.OpenedNoteSymbol == "Sample.Run<T>"));

                host.MultipleTargets = true;
                await editor.SimulateNoteCodeKeyAsync(true);
                await WaitAsync(async () => await editor.GetNoteCodeHighlightCountAsync() == 3);
                var firstWasSelected = false;
                using (var choose = new System.Windows.Forms.Timer { Interval = 50 })
                {
                    choose.Tick += (_, __) =>
                    {
                        var chooser = Application.OpenForms.Cast<Form>()
                            .FirstOrDefault(open => open.Text == "Выбор объявления");
                        if (chooser == null) return;
                        var list = chooser.Controls.OfType<ListView>().Single();
                        firstWasSelected = list.Items[0].Selected;
                        list.Items[0].Selected = false;
                        list.Items[1].Selected = true;
                        choose.Stop();
                        chooser.AcceptButton.PerformClick();
                    };
                    choose.Start();
                    await editor.SimulateNoteCodeClickAsync("Sample.Run(int)");
                    await WaitAsync(() => Task.FromResult(host.OpenedProject == "Second"));
                }
                Assert.True(firstWasSelected);
            }

            var beforeOpen = fileNote.LastOpenedAtUtc;
            host.NavigationSucceeds = false;
            await model.OpenBookmarkAsync(fileNote);
            Assert.Equal(beforeOpen, fileNote.LastOpenedAtUtc);

            model.CaptureUndoState("Изменить название", new[] { fileNote });
            fileNote.Name = "Новое название";
            model.MarkBookmarkModified(fileNote);
            Assert.True(fileNote.ModifiedAtUtc.HasValue && !fileNote.CreatedAtUtc.HasValue);
            host.NavigationSucceeds = true;
            await model.OpenBookmarkAsync(fileNote);
            var lastOpened = fileNote.LastOpenedAtUtc;
            Assert.True(lastOpened > beforeOpen);
            await model.UndoManyAsync(1);

            var restored = await new DocSetDocumentRepository().OpenAsync(model.ActiveDocSetDirectory);
            var restoredFile = restored.State.Sets.SelectMany(set => set.Children).Single(node => node.Id == fileNote.Id);
            Assert.Equal("file-note", restoredFile.Name);
            Assert.Equal(lastOpened, restoredFile.LastOpenedAtUtc);
            Assert.True(!restoredFile.ModifiedAtUtc.HasValue);
            var restoredSource = restored.State.Sets.SelectMany(set => set.Children).Single(node => node.Id == source.Id);
            Assert.Equal(source.CreatedAtUtc, restoredSource.CreatedAtUtc);
            Assert.Equal(source.ModifiedAtUtc, restoredSource.ModifiedAtUtc);

            await VerifyFolderToggleKeepsInlineNameAsync(model, fileNote.Id);
        }

        private static async Task VerifyFolderToggleKeepsInlineNameAsync(DocSetsViewModel model, string id)
        {
            var item = model.SelectNoteById(id);
            Assert.NotNull(item);
            using (var form = new Form { Width = 900, Height = 650, ShowInTaskbar = false })
            using (var control = new DocSetsWinFormsControl(model))
            {
                form.Controls.Add(control);
                form.Show();
                var button = control.Controls.Find("FolderToggle", true).OfType<CheckBox>().Single();
                var tree = FindTrees(control).First(candidate => FindNode(candidate.Root, item) != null);
                tree.SelectedNode = FindNode(tree.Root, item);
                await WaitAsync(() => Task.FromResult(button.Enabled && ReferenceEquals(control.CurrentCommentItem, item)));

                var nameEditor = tree.NodeControls.OfType<NodeTextBox>().Single(editor => editor.EditEnabled);
                nameEditor.BeginEdit();
                Assert.NotNull(tree.CurrentEditor);
                ((TextBox)tree.CurrentEditor).Text = "Папка с новым именем";
                button.Checked = true;
                await WaitAsync(() => Task.FromResult(item.NodeType == NodeType.Folder));
                Assert.Equal("Папка с новым именем", item.Name);
                Assert.True(tree.CurrentEditor == null);
                await model.SaveAsync();
            }

            var saved = await new DocSetDocumentRepository().OpenAsync(model.ActiveDocSetDirectory);
            var folder = saved.State.Sets.SelectMany(set => set.Children).Single(node => node.Id == id);
            Assert.Equal(NodeType.Folder, folder.NodeType);
            Assert.Equal("Папка с новым именем", folder.Name);

            IEnumerable<TreeViewAdv> FindTrees(Control owner)
            {
                foreach (Control child in owner.Controls)
                {
                    if (child is TreeViewAdv tree) yield return tree;
                    foreach (var nested in FindTrees(child)) yield return nested;
                }
            }

            TreeNodeAdv FindNode(TreeNodeAdv root, DocumentItem target)
            {
                if (root.Tag is BookmarkTreeNode tag && ReferenceEquals(tag.Item, target)) return root;
                foreach (var child in root.Children)
                {
                    var match = FindNode(child, target);
                    if (match != null) return match;
                }
                return null;
            }
        }

        private static DocumentItem CreateNote(string id, BookmarkType type, string html)
            => new DocumentItem
            {
                Id = id, Name = id, NodeType = NodeType.Item, Type = type,
                Path = "sample.cs", Symbol = "Sample.Run", ContentFormat = ContentFormat.Html, Content = html
            };

        private static async Task WaitAsync(Func<Task<bool>> condition)
        {
            var timeout = DateTime.UtcNow.AddSeconds(12);
            while (DateTime.UtcNow < timeout)
            {
                if (await condition()) return;
                await Task.Delay(50);
            }
            throw new TimeoutException("Переход по ссылке не открыл ожидаемую заметку или якорь.");
        }

        private sealed class NoteWindow : DocSetsHtmlCommentWindowControl
        {
            public NoteWindow(JoditCommentControl editor) : base(editor, "Jodit")
            {
            }
        }

        private sealed class TestHost : ISolutionContextService, IEditorTrackingService, IUserDialogService,
            IClipboardService, INavigationService, IActiveDocumentService, IPreviewService, INoteCodeNavigationService
        {
            public TestHost(SolutionContext context) => Current = context;
            public SolutionContext Current { get; }
            public int OpenedCode { get; private set; }
            public DocumentItem OpenedFile { get; private set; }
            public string OpenedNoteSymbol { get; private set; }
            public string OpenedProject { get; private set; }
            public bool MultipleTargets { get; set; }
            public bool NavigationSucceeds { get; set; } = true;
            public Task<SolutionContext> GetCurrentAsync() => Task.FromResult(Current);
            public Task TrackFromActiveDocumentAsync(DocumentItem item) => Task.CompletedTask;
            public Task TrackAfterOpenAsync(DocumentItem item) => Task.CompletedTask;
            public Task UpdateTrackedPositionsAsync(IEnumerable<DocumentItem> items) => Task.CompletedTask;
            public string Prompt(string caption, string label, string initialValue = "") => null;
            public bool Confirm(string message, string caption) => false;
            public void ShowInformation(string message, string caption = "DocSets") { }
            public void ShowError(string message, string caption = "DocSets") => throw new InvalidOperationException(message);
            public bool TryGetText(out string text) { text = null; return false; }
            public void SetText(string text) { }
            public Task<bool> OpenBookmarkAsync(DocumentItem item)
            {
                if (NavigationSucceeds) OpenedCode++;
                return Task.FromResult(NavigationSucceeds);
            }
            public Task<bool> OpenFileAsync(DocumentItem file)
            {
                OpenedFile = file;
                return Task.FromResult(true);
            }
            public Task<bool> OpenSymbolAsync(string symbol, string project) => Task.FromResult(false);
            public Task OpenUrlAsync(string url) => Task.CompletedTask;
            public Task<DocumentItem> CreateBookmarkAsync() => Task.FromResult<DocumentItem>(null);
            public Task<DocumentItem> CreateClassBookmarkAsync() => Task.FromResult<DocumentItem>(null);
            public Task<ActiveDocumentContext> GetContextAsync() => Task.FromResult<ActiveDocumentContext>(null);
            public Task<ActiveSymbolReference> GetSymbolReferenceAsync(string selectedText)
                => Task.FromResult<ActiveSymbolReference>(null);
            public Task<string> GetPreviewAsync(DocumentItem item, CancellationToken cancellationToken)
                => Task.FromResult(string.Empty);
            public Task<IReadOnlyList<string>> FindNoteCodeNamesAsync(IReadOnlyList<string> names)
                => Task.FromResult<IReadOnlyList<string>>(new[] { "Sample", "Sample.Run", "Sample.Run<T>",
                    "Sample.Run(int)" }.Where(names.Contains).ToArray());
            public Task<IReadOnlyList<NoteCodeTarget>> FindNoteCodeTargetsAsync(string name, string preferredProject)
                => Task.FromResult<IReadOnlyList<NoteCodeTarget>>(MultipleTargets
                    ? new[] { new NoteCodeTarget { Symbol = name, Project = "First" },
                        new NoteCodeTarget { Symbol = name, Project = "Second" } }
                    : new[] { new NoteCodeTarget { Symbol = name } });
            public Task<bool> OpenNoteCodeTargetAsync(string name, NoteCodeTarget target)
            {
                OpenedNoteSymbol = name;
                OpenedProject = target.Project;
                return Task.FromResult(true);
            }
        }
    }
}
