using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DocSets.Tests
{
    [TestClass]
    public sealed class ExternalSymbolDropIntegrationTests
    {
        [TestMethod]
        public void ExternalDropPipelineInsertsJoditHtmlLink()
            => RunOnStaAsync(TestExternalDropAsync);

        [TestMethod]
        public void NoteLinksOpenNotesAndAnchors()
            => RunOnStaAsync(NoteLinkNavigationIntegrationTests.RunAsync);

        private static void RunOnStaAsync(Func<string, Task> test)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                    var task = RunAsync(test);
                    while (!task.IsCompleted)
                    {
                        Application.DoEvents();
                        Thread.Sleep(10);
                    }
                    task.GetAwaiter().GetResult();
                }
                catch (Exception exception) { failure = exception; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!thread.Join(TimeSpan.FromMinutes(2)))
                throw new TimeoutException("Тест общего DragDrop-конвейера не завершился за две минуты.");
            if (failure != null) throw new Exception("Ошибка общего DragDrop-конвейера.", failure);
        }

        private static async Task RunAsync(Func<string, Task> test)
        {
            var root = Path.Combine(Path.GetTempPath(), "DocSets.ExternalDropTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                await test(root);
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        private static async Task TestExternalDropAsync(string root)
        {
            TestLinkDialog();
            await TestJoditAsync(root);
        }

        private static void TestLinkDialog()
        {
            using (var dialog = new NoteLinkDialog("https://example.test/", "Пример", null, "https://example.test/",
                (kind, source) =>
                {
                    Assert.Equal("file", kind);
                    Assert.Equal("Sample.Worker.Stop", source.Target);
                    Assert.Equal("Sample", source.Project);
                    return Task.FromResult(new DocumentLink { Target = "src/Worker.cs", SourceId = "shared" });
                }))
            {
                dialog.Show();
                var tabs = (TabControl)dialog.Controls.Find("LinkTabs", true)[0];
                var json = dialog.Controls.Find("LinkJson", true)[0];
                var caption = (TextBox)dialog.Controls.Find("caption", true)[0];
                Assert.Equal("Text", tabs.SelectedTab.Text);
                Assert.Equal("Пример", caption.Text);
                caption.Text = "Новый текст";
                Assert.True(json.Text.Contains("\"caption\": \"Новый текст\""));
                tabs.SelectedIndex = 1;
                var kind = (ComboBox)dialog.Controls.Find("kind", true)[0];
                kind.SelectedIndex = 1;
                var properties = (PropertyGrid)dialog.Controls.Find("LinkProperties", true)[0];
                var model = properties.SelectedObject;
                TypeDescriptor.GetProperties(model)["target"].SetValue(model, "Sample.Worker.Run");
                TypeDescriptor.GetProperties(model)["project"].SetValue(model, "Sample");
                Assert.True(json.Text.Contains("\"kind\": \"symbol\"") && json.Text.Contains("Sample.Worker.Run"));

                tabs.SelectedIndex = 0;
                json.Text = json.Text.Replace("Sample.Worker.Run", "Sample.Worker.Stop");
                tabs.SelectedIndex = 1;
                model = ((PropertyGrid)dialog.Controls.Find("LinkProperties", true)[0]).SelectedObject;
                Assert.Equal("Sample.Worker.Stop", (string)TypeDescriptor.GetProperties(model)["target"].GetValue(model));
                ((ComboBox)dialog.Controls.Find("kind", true)[0]).SelectedIndex = 2;
                Assert.True(json.Text.Contains("src/Worker.cs") && json.Text.Contains("shared"));
                model = ((PropertyGrid)dialog.Controls.Find("LinkProperties", true)[0]).SelectedObject;
                TypeDescriptor.GetProperties(model)["target"].SetValue(model, "src/Other.cs");
                ((ComboBox)dialog.Controls.Find("kind", true)[0]).SelectedIndex = 1;
                Assert.True(json.Text.Contains("Sample.Worker.Stop") && !json.Text.Contains("Other.cs"));
                ((ComboBox)dialog.Controls.Find("kind", true)[0]).SelectedIndex = 2;
                Assert.True(json.Text.Contains("src/Other.cs"));
                ((ComboBox)dialog.Controls.Find("kind", true)[0]).SelectedIndex = 1;
                tabs.SelectedIndex = 0;
                var validJson = json.Text;
                json.Text = "{";
                tabs.SelectedIndex = 1;
                Assert.Equal("Text", tabs.SelectedTab.Text);
                json.Text = validJson;
                dialog.AcceptButton.PerformClick();
                Assert.Equal("https://docsets.local/symbol/Sample%7CSample.Worker.Stop", dialog.Href);
                Assert.Equal("Новый текст", dialog.Caption);
            }

            using (var dialog = new NoteLinkDialog("https://example.test/", "Пример", null, "https://example.test/"))
            {
                dialog.Show();
                var json = dialog.Controls.Find("LinkJson", true)[0];
                json.Text = json.Text.Replace("Пример", "Из JSON");
                Assert.Equal("Из JSON", dialog.Controls.Find("caption", true)[0].Text);
                var kind = (ComboBox)dialog.Controls.Find("kind", true)[0];
                kind.SelectedItem = "Просто текст";
                Assert.True(json.Text.Contains("\"kind\": \"text\"") && !json.Text.Contains("\"target\""));
                kind.SelectedItem = "URL";
                Assert.True(json.Text.Contains("https://example.test/"));
                kind.SelectedItem = "Просто текст";
                dialog.AcceptButton.PerformClick();
                Assert.Equal(DialogResult.OK, dialog.DialogResult);
                Assert.True(dialog.Href == null && dialog.Bookmark == null);
                Assert.Equal("Из JSON", dialog.Caption);
            }

            var link = DocumentLinkService.CreateEmbeddedBookmarkLink(CreateCodeBookmark("Run();"));
            using (var dialog = new NoteLinkDialog(HtmlWebEditorCommentControl.GetEditorLinkHref(link),
                "Фрагмент", null, "bookmark:" + link.Target))
            {
                dialog.Show();
                ((TabControl)dialog.Controls.Find("LinkTabs", true)[0]).SelectedIndex = 1;
                var model = ((PropertyGrid)dialog.Controls.Find("LinkProperties", true)[0]).SelectedObject;
                TypeDescriptor.GetProperties(model)["line"].SetValue(model, 50);
                const string selectedText = "Stop();\r\nRun();";
                var input = (TextBox)dialog.Controls.Find("selectedText", true)[0];
                Assert.True(input.Multiline);
                var split = (SplitContainer)dialog.Controls.Find("SelectedTextSplit", true)[0];
                var initialHeight = input.Height;
                split.SplitterDistance -= 30;
                Assert.True(input.Height > initialHeight);
                input.Text = selectedText;
                dialog.AcceptButton.PerformClick();
                Assert.True(DocumentLinkService.TryGetEmbeddedBookmark(
                    DocumentLink.EmbeddedBookmarkPrefix + dialog.Bookmark, out var updated));
                Assert.Equal(50, updated.Line);
                Assert.Equal(selectedText, updated.EditorState.SelectedText);
            }
        }

        private static async Task TestJoditAsync(string root)
        {
            using (var form = new Form { Width = 800, Height = 500, ShowInTaskbar = false })
            using (var editor = new JoditCommentControl(Path.Combine(root, "Jodit")) { Dock = DockStyle.Fill })
            {
                form.Controls.Add(editor);
                form.Show();
                await WaitUntilAsync(() => editor.IsReady, "Jodit не инициализирован.");
                await TestLineIndentAsync(editor);
                await TestEmbeddedCodeBookmarkAsync(editor);
                await TestRemoveLinkAsync(editor);
                const string initialHtml = "<p>BeforeAfter</p><p>Earlier</p>";
                editor.LoadComment(initialHtml);
                await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()).Contains("BeforeAfter"),
                    "Jodit не загрузил исходный HTML.");
                var received = false;
                editor.ExternalSymbolDropRequested += text =>
                {
                    received = text == "Display";
                    editor.InsertResolvedLink(CreateLink());
                };
                await editor.SetTestSelectionAsync("BeforeAfterEarlier".Length);
                var webView = editor.Controls.OfType<Microsoft.Web.WebView2.WinForms.WebView2>().Single();
                await webView.ExecuteScriptAsync("document.execCommand('insertText', false, ' edit')");
                var beforeDrop = await editor.GetCurrentCommentAsync();
                Assert.True(beforeDrop.Contains(" edit"), "Jodit не вставил текст перед перетаскиванием.");
                await editor.SetTestSelectionAsync(6);
                var result = await editor.SimulateExternalTextDropAsync("Display");
                AssertDropAccepted(result, "Jodit");
                Assert.True(result.PreviewMoved, "Каретка вставки не переместилась за указателем.");
                Assert.True(result.PreviewCleared, "Каретка вставки осталась после выхода или Drop.");
                await WaitUntilAsync(() => received, "Jodit не передал Drop в общий C#-конвейер.");
                await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync())
                    .Contains("symbol:test|DocSets.DocumentItem.Display"), "Jodit не вставил ссылку.");
                var html = await editor.GetCurrentCommentAsync();
                Assert.True(html.Contains("Before ") && html.Contains("DocumentItem.Display") &&
                            html.Contains(" After") && html.Contains("symbol:test|DocSets.DocumentItem.Display"),
                    "Jodit не вставил HTML-ссылку с пробелами. Получено: " + html);
                Assert.True((await editor.GetFirstLinkFontFamilyAsync()).StartsWith("Consolas", StringComparison.OrdinalIgnoreCase));
                await AssertDropUndoRedoAsync(editor, beforeDrop, html);
                await editor.SimulateHistoryCommandAsync("undo");
                await editor.SimulateHistoryCommandAsync("undo");
                var undone = await editor.GetCurrentCommentAsync();
                Assert.Equal(initialHtml, undone,
                    "Предыдущее изменение должно отменяться отдельно от вставки ссылки. Получено: " + undone);
            }
        }

        private static async Task TestRemoveLinkAsync(JoditCommentControl editor)
        {
            const string original = "<p>До <a href=\"https://example.test/\"><strong>текст</strong></a> после</p>";
            editor.LoadComment(original);
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == original,
                "Jodit не загрузил ссылку для преобразования в текст.");
            var changed = false;
            EventHandler onChange = (_, __) => changed = true;
            editor.CommentChanged += onChange;
            try
            {
                Assert.True(await editor.SimulateRemoveFirstLinkAsync());
                await WaitUntilAsync(() => changed, "Снятие ссылки не пометило заметку изменённой.");
            }
            finally { editor.CommentChanged -= onChange; }
            Assert.Equal("<p>До <strong>текст</strong> после</p>", await editor.GetCurrentCommentAsync());
            await editor.SimulateHistoryCommandAsync("undo");
            Assert.Equal(original, await editor.GetCurrentCommentAsync());
        }

        private static async Task TestLineIndentAsync(JoditCommentControl editor)
        {
            editor.LoadComment("<p><b>One</b><br><a href=\"https://example.test/\">Two</a><br>Three</p>");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()).Contains("Three"),
                "Jodit не загрузил строки HTML.");
            await editor.SetTestSelectionAsync(0, 6);
            await editor.SimulateIndentKeyAsync(false);
            var html = await editor.GetCurrentCommentAsync();
            Assert.Equal(2, html.Split(new[] { "margin-left: 24pt" }, StringSplitOptions.None).Length - 1);
            Assert.True(html.Contains("<b>One</b>") && html.Contains(">Two</a>") && html.Contains("<p>Three</p>"), html);
            Assert.Equal("    One\n    Two", await editor.GetTestIndentedSelectionTextAsync());
            await editor.SimulateIndentKeyAsync(true);
            Assert.False((await editor.GetCurrentCommentAsync()).Contains("margin-left"));
            await editor.SimulateIndentKeyAsync(false, undo: true);
            Assert.Equal(html, await editor.GetCurrentCommentAsync());
            await editor.SimulateIndentKeyAsync(false, undo: true);
            Assert.False((await editor.GetCurrentCommentAsync()).Contains("margin-left"));

            editor.LoadComment(html);
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()).Contains("margin-left"),
                "Jodit не загрузил абзацы с отступом.");
            await editor.SetTestSelectionAsync(1, 1);
            Assert.True((await editor.GetTestSelectionClipboardHtmlAsync()).Contains(
                "<p style=\"margin-left: 24pt;\"><b>n</b></p>"));

            editor.LoadComment("<pre><code>One\nTwo\nThree</code></pre>");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()).Contains("<pre>"),
                "Jodit не загрузил блок кода.");
            await editor.SetTestSelectionAsync(0, 8);
            await editor.SimulateIndentKeyAsync(false);
            var codeHtml = await editor.GetCurrentCommentAsync();
            Assert.True(codeHtml.Contains("    One\n    Two\nThree"), codeHtml);
            await editor.SimulateIndentKeyAsync(true);
            Assert.True((await editor.GetCurrentCommentAsync()).Contains("One\nTwo\nThree"));

            editor.LoadComment("<p style=\"margin-left: 48pt;\">First</p><p>Second</p>");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()).Contains("48pt"),
                "Jodit не загрузил абзац с двумя уровнями отступа.");
            await editor.SetTestSelectionAsync(0);
            await editor.SimulateIndentKeyAsync(false, backspace: true);
            Assert.True((await editor.GetCurrentCommentAsync()).Contains("margin-left: 24pt;"));
            await editor.SimulateIndentKeyAsync(false, backspace: true);
            Assert.True((await editor.GetCurrentCommentAsync()).Contains("<p>First</p><p>Second</p>"));

            editor.LoadComment("<pre><code>        One\nTwo</code></pre>");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()).Contains("        One"),
                "Jodit не загрузил код с двумя уровнями отступа.");
            await editor.SetTestSelectionAsync(8);
            await editor.SimulateIndentKeyAsync(false, backspace: true);
            Assert.True((await editor.GetCurrentCommentAsync()).Contains("<code>    One\nTwo</code>"));
            await editor.SimulateIndentKeyAsync(false, backspace: true);
            Assert.True((await editor.GetCurrentCommentAsync()).Contains("<code>One\nTwo</code>"));
        }

        private static async Task TestEmbeddedCodeBookmarkAsync(JoditCommentControl editor)
        {
            const string selectedCode = "if (ready)\r\n    Run();";
            const string beforeDrop = "<p>Code:</p>";
            editor.LoadComment(beforeDrop);
            await WaitUntilAsync(async () =>
                (await editor.GetCurrentCommentAsync()).Contains("Code:"),
                "Jodit не загрузил заметку для проверки ссылки на выделенный код.");
            await editor.SetTestSelectionAsync(5);
            var codeLink = DocumentLinkService.CreateEmbeddedBookmarkLink(
                CreateCodeBookmark(selectedCode));
            string activatedLink = null;
            editor.LinkActivated += target => activatedLink = target;
            void InsertCodeLink(string _) => editor.InsertEmbeddedBookmarkLink(codeLink);
            editor.ExternalSymbolDropRequested += InsertCodeLink;
            AssertDropAccepted(await editor.SimulateExternalTextDropAsync(selectedCode), "Jodit");
            editor.ExternalSymbolDropRequested -= InsertCodeLink;
            await WaitUntilAsync(async () =>
            {
                var value = await editor.GetCurrentCommentAsync();
                return value.Contains("bookmark:embedded-v1") &&
                       value.Contains("data-docsets-code-bookmark=") &&
                       value.Contains("if (ready)") &&
                       !value.Contains(codeLink.Target);
            }, "Jodit не сохранил короткую ссылку и payload минимальной кодовой закладки.");
            var savedHtml = await editor.GetCurrentCommentAsync();
            await AssertDropUndoRedoAsync(editor, beforeDrop, savedHtml);
            editor.LoadComment(savedHtml);
            await WaitUntilAsync(async () =>
                (await editor.GetCurrentCommentAsync()).Contains(
                    "data-docsets-code-bookmark="),
                "Jodit потерял payload кодовой закладки после повторной загрузки заметки.");
            Assert.True((await editor.GetFirstLinkFontFamilyAsync()).StartsWith("Consolas", StringComparison.OrdinalIgnoreCase));
            await editor.SimulateFirstLinkClickAsync();
            await WaitUntilAsync(() => string.Equals(activatedLink,
                    "bookmark:" + codeLink.Target, StringComparison.Ordinal),
                "Jodit не вернул payload кодовой закладки при клике.");
            Assert.True(DocumentLinkService.TryGetEmbeddedBookmark(
                activatedLink.Substring("bookmark:".Length), out var restored));
            Assert.Equal(selectedCode, restored.EditorState.SelectedText);

            editor.LoadComment("<p>Code:</p>");
            await WaitUntilAsync(async () => !(await editor.GetCurrentCommentAsync())
                .Contains("data-docsets-code-bookmark="), "Jodit не очистил заметку перед вставкой.");
            await editor.SetTestSelectionAsync(5);
            var href = HtmlWebEditorCommentControl.GetEditorLinkHref(codeLink);
            var clipboardHtml = HtmlWebEditorCommentControl.BuildClipboardHtml(
                "<a data-docsets-copy-link=\"1\" href=\"" + href + "\">Фрагмент кода</a>");
            await editor.SimulateLinkPasteAsync(clipboardHtml, DocumentLinkService.ToMarkdown(codeLink));
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == savedHtml,
                "Вставка ссылки должна создать тот же HTML, что и перетаскивание выделенного кода.");
        }

        private static async Task AssertDropUndoRedoAsync(JoditCommentControl editor, string beforeDrop, string afterDrop)
        {
            await editor.SimulateHistoryCommandAsync("undo");
            Assert.Equal(beforeDrop, await editor.GetCurrentCommentAsync(),
                "Undo должен отменить вставку ссылки за одну команду.");
            await editor.SimulateHistoryCommandAsync("redo");
            Assert.Equal(afterDrop, await editor.GetCurrentCommentAsync(),
                "Redo должен восстановить ссылку и её содержимое за одну команду.");
        }

        private static DocumentItem CreateCodeBookmark(string selectedText) => new DocumentItem
        {
            Name = "Run",
            NodeType = NodeType.Item,
            Type = BookmarkType.Symbol,
            Symbol = "Sample.Worker.Run()",
            Project = "Sample",
            Path = "src/Worker.cs",
            Line = 40,
            Column = 9,
            EditorState = new EditorState
            {
                CaretLineOffset = 2,
                CaretColumn = 15,
                HasSelection = true,
                SelectionStartLineOffset = 1,
                SelectionStartColumn = 9,
                SelectionEndLineOffset = 2,
                SelectionEndColumn = 11,
                FirstVisibleLineOffset = -5,
                SelectedText = selectedText,
                CodePreview = new string('x', 10000)
            }
        };

        private static DocumentLink CreateLink() => new DocumentLink
        {
            Kind = DocumentLinkKind.Symbol,
            Caption = "DocumentItem.Display",
            Target = "DocSets.DocumentItem.Display",
            Project = "test"
        };

        private static void AssertDropAccepted(ExternalDropTestResult result, string editor)
        {
            Assert.NotNull(result, editor + ": нет результата DragDrop.");
            Assert.True(result.Accepted, editor + ": события DragOver/Drop не были отменены.");
            Assert.Equal("copy", result.DropEffect, editor + ": операция не объявлена как Copy.");
        }

        private static async Task WaitUntilAsync(Func<bool> condition, string message)
            => await WaitUntilAsync(() => Task.FromResult(condition()), message);

        private static async Task WaitUntilAsync(Func<Task<bool>> condition, string message)
        {
            var limit = DateTime.UtcNow.AddSeconds(60);
            while (DateTime.UtcNow < limit)
            {
                Application.DoEvents();
                if (await condition()) return;
                await Task.Delay(50);
            }
            throw new TimeoutException(message);
        }
    }
}
