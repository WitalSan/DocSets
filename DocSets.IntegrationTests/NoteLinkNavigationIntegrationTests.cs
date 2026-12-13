using System;
using System.Collections.Generic;
using System.IO;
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
                "<p>Заметка файла</p><p><span id=\"section\">Целевой фрагмент</span></p>");
            sourceGroup.Children.Add(source);
            separateGroup.Children.Add(symbolNote);
            separateGroup.Children.Add(fileNote);
            model.SetSelectedNodes(new[] { source });

            using (var form = new Form { Width = 700, Height = 500, ShowInTaskbar = false })
            using (var editor = new JoditCommentControl(Path.Combine(root, "NoteLinkWebView")))
            using (var window = new NoteWindow(editor))
            {
                form.Controls.Add(window);
                form.Show();
                await window.AttachAsync(model, null, source);
                await WaitAsync(async () => editor.IsReady &&
                    (await editor.GetCurrentCommentAsync()).Contains("К заметке символа"));

                await editor.SimulateFirstLinkClickAsync();
                await WaitAsync(async () => ReferenceEquals(model.SelectedNode, symbolNote) &&
                    (await editor.GetCurrentCommentAsync()).Contains("Заметка символа"));
                Assert.True(ReferenceEquals(model.SelectedSet, separateGroup));

                await editor.SimulateFirstLinkClickAsync();
                await WaitAsync(async () => ReferenceEquals(model.SelectedNode, fileNote) &&
                    await editor.GetSelectedTextAsync() == "Целевой фрагмент");
                Assert.Equal(0, host.OpenedCode);
                Assert.True(model.SelectNoteById("missing-note") == null);
                Assert.True(ReferenceEquals(model.SelectedNode, fileNote));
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
            IClipboardService, INavigationService, IActiveDocumentService, IPreviewService
        {
            public TestHost(SolutionContext context) => Current = context;
            public SolutionContext Current { get; }
            public int OpenedCode { get; private set; }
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
            public Task OpenBookmarkAsync(DocumentItem item) { OpenedCode++; return Task.CompletedTask; }
            public Task<bool> OpenSymbolAsync(string symbol, string project) => Task.FromResult(false);
            public Task OpenUrlAsync(string url) => Task.CompletedTask;
            public Task<DocumentItem> CreateBookmarkAsync() => Task.FromResult<DocumentItem>(null);
            public Task<DocumentItem> CreateClassBookmarkAsync() => Task.FromResult<DocumentItem>(null);
            public Task<ActiveDocumentContext> GetContextAsync() => Task.FromResult<ActiveDocumentContext>(null);
            public Task<ActiveSymbolReference> GetSymbolReferenceAsync(string selectedText)
                => Task.FromResult<ActiveSymbolReference>(null);
            public Task<string> GetPreviewAsync(DocumentItem item, CancellationToken cancellationToken)
                => Task.FromResult(string.Empty);
        }
    }
}
