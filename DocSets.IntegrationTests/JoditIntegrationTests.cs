using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DocSets.Tests
{
    [TestClass]
    public sealed class JoditIntegrationTests
    {
        [TestMethod]
        public void HtmlTableFormattingAndAssetLinkRoundTripThroughJodit()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                    var task = RunAsync();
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
                throw new TimeoutException("Интеграционный тест Jodit не завершился за две минуты.");
            if (failure != null) throw new Exception("Ошибка интеграционного теста Jodit.", failure);
        }

        private static async Task RunAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), "DocSets.JoditIntegrationTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var assetDirectory = Path.Combine(root, "assets");
                var imageDirectory = Path.Combine(assetDirectory, "images");
                Directory.CreateDirectory(imageDirectory);
                File.WriteAllBytes(Path.Combine(imageDirectory, "test.png"), Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Y9Z9WQAAAAASUVORK5CYII="));
                using (var form = new Form { Width = 900, Height = 600, ShowInTaskbar = false })
                using (var editor = new JoditCommentControl(Path.Combine(root, "WebView2"))
                {
                    Dock = DockStyle.Fill
                })
                {
                    form.Controls.Add(editor);
                    form.Show();
                    editor.SetAssetDirectory(assetDirectory);
                    await WaitUntilAsync(() => editor.IsReady,
                        "Jodit не инициализирован. Этап: " + editor.InitializationStage);

                    editor.SetToolbarVisible(false);
                    await WaitUntilAsync(async () => !await editor.IsToolbarVisibleAsync(),
                        "Jodit не скрыл панель инструментов.");
                    editor.SetToolbarVisible(true);
                    await WaitUntilAsync(async () => await editor.IsToolbarVisibleAsync(),
                        "Jodit не восстановил панель инструментов.");

                    await AssertOutliningAsync(editor);
                    await AssertExternalUrlPasteAsync(editor);

                    var html =
                        "<h2 style=\"color:#c00000\">Проверка Jodit</h2>" +
                        "<table><tbody><tr><td><strong>Ячейка</strong></td><td>2</td></tr></tbody></table>" +
                        "<p><a href=\"symbol:test|DocSets.DocumentItem.Display\">Display</a></p>" +
                        "<p><img src=\"asset:images/test.png\" alt=\"test\"></p>";
                    editor.LoadComment(html);
                    await WaitUntilAsync(async () =>
                    {
                        var value = await editor.GetCurrentCommentAsync();
                        return value.Contains("Проверка Jodit") &&
                               value.Contains("<table") &&
                               value.Contains("symbol:test|DocSets.DocumentItem.Display") &&
                               value.Contains("asset:images/test.png");
                    }, "Jodit не сохранил таблицу, ссылку или asset-ссылку.");
                    await WaitUntilAsync(async () => await editor.AreImagesLoadedAsync(),
                        "Jodit не загрузил существующее изображение из assets DocSets.");

                    string activatedLink = null;
                    editor.LinkActivated += target => activatedLink = target;
                    editor.LoadComment("<p><a href=\"https://docsets.local/bookmark/" +
                        "onenote-test-3#onenote-object-test\">OneNote link</a></p>");
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains(
                            "bookmark:onenote-test-3#onenote-object-test"),
                        "Jodit потерял fragment внутренней ссылки при загрузке.");
                    await editor.SimulateFirstLinkClickAsync();
                    await WaitUntilAsync(() => activatedLink ==
                        "bookmark:onenote-test-3#onenote-object-test",
                        "Клик Jodit не передал bookmark и fragment в Desktop.");

                    editor.LoadComment("<p><span class=\"docsets-attachment\" " +
                        "data-docsets-attachment=\"asset:files/sample.docx\" " +
                        "data-docsets-attachment-name=\"sample.docx\" contenteditable=\"false\">" +
                        "<span class=\"docsets-attachment-icon\">file</span>" +
                        "<span class=\"docsets-attachment-name\">sample.docx</span></span></p>");
                    await WaitUntilAsync(async () =>
                    {
                        var value = await editor.GetCurrentCommentAsync();
                        return value.Contains("data-docsets-attachment=\"asset:files/sample.docx\"") &&
                               value.Contains("sample.docx");
                    }, "Jodit потерял относительную asset-ссылку вложенного файла.");

                    var attachmentStorage = new AssetStorageService();
                    editor.FileAttachmentSaveRequested += (bytes, name) =>
                        attachmentStorage.SaveFileAsync(Path.GetDirectoryName(assetDirectory), bytes, name);
                    await AssertAttachmentAsync(editor, attachmentStorage, assetDirectory,
                        "Файл #1 & тест.pdf", new byte[] { 1, 2, 3 }, false);
                    await AssertAttachmentAsync(editor, attachmentStorage, assetDirectory,
                        "Пустой файл.txt", Array.Empty<byte>(), true);

                    editor.LoadComment("<p>До объекта</p><div id=\"onenote-object-test\">" +
                        "Начало целевого объекта</div><p>После объекта</p>");
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("Начало целевого объекта"),
                        "Jodit не загрузил объект для проверки перехода.");
                    await editor.ScrollToAnchorAsync("onenote-object-test");
                    Assert.Equal("Начало целевого объекта", await editor.GetSelectedTextAsync());

                    editor.LoadComment("<p><span class=\"docsets-note-tag\" " +
                        "data-docsets-note-tag-id=\"tag-1\" data-docsets-tag-style-id=\"todo\" " +
                        "data-docsets-tag-state=\"active\" data-docsets-tag-behavior=\"checkbox\" " +
                        "data-docsets-tag-icon=\"checkbox\" data-docsets-tag-name=\"Todo\">" +
                        "<span class=\"docsets-note-tag-content\">Task</span>" +
                        "</span></p>");
                    await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()).Contains(
                        "data-docsets-tag-state=\"active\""),
                        "Jodit did not load the semantic NoteTag span.");
                    await Task.Delay(750);
                    Assert.True(await editor.HasFirstNoteTagIconAsync(),
                        "Jodit removed the NoteTag icon host during delayed DOM normalization.");
                    await editor.SimulateFirstNoteTagClickAsync();
                    await WaitUntilAsync(async () =>
                    {
                        var value = await editor.GetCurrentCommentAsync();
                        return value.Contains("data-docsets-tag-state=\"completed\"") &&
                               value.Contains("data-docsets-note-tag-completed-at=") &&
                               value.Contains("☑");
                    }, "Jodit did not complete the NoteTag checkbox or persist its timestamp.");

                    editor.SetNoteTagStyles(new[]
                    {
                        new NoteTagStyle { Id = "todo", Name = "Todo", Icon = "checkbox",
                            Color = "#107c10", Behavior = NoteTagBehavior.Checkbox },
                        new NoteTagStyle { Id = "important", Name = "Important", Icon = "important",
                            Color = "#d13438", Behavior = NoteTagBehavior.Marker }
                    });
                    editor.LoadComment("<p>First line</p><p>Second line</p>");
                    await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()).Contains("Second line"),
                        "Jodit did not load lines for the NoteTag toolbar test.");
                    Assert.True(await editor.IsNoteTagsToolbarNextToCodeAsync(),
                        "Tags toolbar control is not located immediately after Code.");
                    await editor.SimulateNoteTagToolbarToggleAsync("todo", 0, 21);
                    await WaitUntilAsync(async () =>
                        CountOccurrences(await editor.GetCurrentCommentAsync(),
                            "data-docsets-tag-style-id=\"todo\"") == 1,
                        "Tags toolbar must apply the style only to the current caret line.");
                    Assert.True(await editor.IsNoteTagCheckedAsync("todo", 0, 21),
                        "Tags dropdown did not mark the style assigned to the current line as checked.");
                    await editor.OpenNoteTagsMenuAsync(0, 0);
                    Assert.True(await editor.IsNoteTagCheckedInMenuAsync("todo"),
                        "The real Tags menu did not check the style assigned to the caret line.");
                    await editor.ClickNoteTagInMenuAsync("todo");
                    await WaitUntilAsync(async () => !(await editor.GetCurrentCommentAsync()).Contains(
                        "data-docsets-tag-style-id=\"todo\""),
                        "Clicking a checked style in the real Tags menu did not remove it.");
                    await editor.ClickNoteTagInMenuAsync("todo");
                    await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()).Contains(
                            "data-docsets-tag-style-id=\"todo\""),
                        "Clicking an unchecked style in the real Tags menu did not assign it.");
                    await editor.SimulateBackspaceAtFirstNoteTagAsync();
                    await WaitUntilAsync(async () =>
                    {
                        var value = await editor.GetCurrentCommentAsync();
                        return !value.Contains("data-docsets-tag-style-id=\"todo\"") &&
                               value.Contains("First line");
                    }, "Backspace at the tag icon did not remove only the tag while preserving line text.");
                    await editor.SimulateNoteTagToolbarToggleAsync("todo", 0, 0);
                    await editor.SimulateNoteTagToolbarToggleAsync("important", 0, 0);
                    await WaitUntilAsync(async () =>
                        CountOccurrences(await editor.GetCurrentCommentAsync(),
                            "data-docsets-tag-style-id=") == 2,
                        "The editor did not create two tags on the same line.");
                    await editor.SimulateBackspaceAtNestedNoteTagAsync();
                    await WaitUntilAsync(async () =>
                    {
                        var value = await editor.GetCurrentCommentAsync();
                        return CountOccurrences(value, "data-docsets-tag-style-id=") == 1 &&
                               value.Contains("data-docsets-tag-style-id=\"important\"") &&
                               value.Contains("First line");
                    }, "Backspace removed more than the tag immediately before the caret.");
                    Assert.True(await editor.IsCaretInsideRemainingNoteTagAsync(),
                        "Backspace moved the caret to the beginning of the line instead of preserving its position.");

                    editor.LoadComment("<p>Alpha selected range Omega</p>");
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("selected range"),
                        "Jodit did not load text for the range-anchor test.");
                    await editor.SetTestSelectionAsync(6, 14);
                    var rangeAnchor = await editor.SimulateCreateAnchorAsync();
                    Assert.False(string.IsNullOrWhiteSpace(rangeAnchor),
                        "Jodit did not create an anchor for selected text.");
                    await WaitUntilAsync(async () =>
                    {
                        var value = await editor.GetCurrentCommentAsync();
                        return value.Contains("id=\"" + rangeAnchor + "\"") &&
                               value.Contains("data-docsets-anchor-end=\"" + rangeAnchor + "\"");
                    }, "Jodit did not persist both range-anchor markers.");
                    await editor.SetTestSelectionAsync(0);
                    await editor.ScrollToAnchorAsync(rangeAnchor);
                    Assert.Equal("selected range", await editor.GetSelectedTextAsync());

                    editor.LoadComment("<p>Empty anchor</p>");
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("Empty anchor"),
                        "Jodit did not load text for the empty-anchor test.");
                    await editor.SetTestSelectionAsync(5);
                    var emptyAnchor = await editor.SimulateCreateAnchorAsync();
                    await editor.SetTestSelectionAsync(0);
                    await editor.ScrollToAnchorAsync(emptyAnchor);
                    Assert.True(await editor.IsCaretAtAnchorStartAsync(emptyAnchor),
                        "Navigation to an empty anchor did not position the caret.");

                    var imageRequested = false;
                    var formattedImageRequested = false;
                    editor.ImageInsertionRequested += (data, mime, name, requestId) =>
                    {
                        imageRequested = data == "AQID" && mime == "image/png" &&
                                         name == "clipboard.png";
                        formattedImageRequested = data == "AQID" && mime == "image/png" &&
                                                  name == "formatted.png";
                        editor.CompleteImage("asset:images/clipboard.png", requestId);
                    };
                    await editor.SimulateImageInsertionAsync("AQID", "image/png", "clipboard.png");
                    await WaitUntilAsync(async () => imageRequested &&
                        (await editor.GetCurrentCommentAsync()).Contains(
                            "asset:images/clipboard.png"),
                        "Jodit не провёл изображение через общее asset-хранилище.");

                    editor.LoadComment("<p>Форматированное изображение</p>");
                    await editor.SimulateMixedPasteAsync(
                        "<p><img src=\"https://example.test/external.png\" " +
                        "alt=\"Picture background\" width=\"184\" height=\"184\"></p>",
                        "Picture background", "AQID", "image/png", "formatted.png", "formatted");
                    await WaitUntilAsync(async () =>
                    {
                        var value = await editor.GetCurrentCommentAsync();
                        return formattedImageRequested &&
                               value.Contains("asset:images/clipboard.png") &&
                               !value.Contains("example.test/external.png") &&
                               value.Contains("alt=\"Picture background\"") &&
                               value.Contains("width=\"184\"");
                    }, "Форматированная вставка не перенесла изображение в assets или потеряла атрибуты.");

                    editor.LoadComment("<p>Начало</p>");
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("Начало"),
                        "Jodit не подготовился к проверке смешанного буфера.");
                    await editor.SimulateMixedPasteAsync(
                        "<table><tbody><tr><td style=\"color:#c00000\">OneNote</td></tr></tbody></table>",
                        "OneNote", "AQID", "image/png", "onenote.png", "formatted");
                    await WaitUntilAsync(async () =>
                    {
                        var value = await editor.GetCurrentCommentAsync();
                        return value.Contains("<table") && value.Contains("OneNote") &&
                               !value.Contains("onenote.png");
                    }, "При смешанном буфере Jodit выбрал изображение вместо HTML.");
                    editor.LoadComment("<p>Сессия A</p>");
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("Сессия A"),
                        "Jodit не загрузил первую тестовую сессию.");
                    await editor.SimulateMixedPasteAsync(
                        string.Empty, " изменение", string.Empty,
                        "image/png", "unused.png", "text");
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("изменение"),
                        "Jodit не создал изменение для истории.");

                    const string codeHtml =
                        "<pre class=\"docsets-code-block\" data-language=\"python\">" +
                        "<code class=\"language-python\">" +
                        "def calculate(value):\n" +
                        "    if value &gt; 0:\n" +
                        "        return \"ok\"\n" +
                        "    return \"none\"" +
                        "</code></pre><p><br></p>";
                    editor.LoadComment(codeHtml);
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("def calculate"),
                        "Jodit не загрузил блок Python для проверки подсветки.");
                    var htmlBeforeHighlight = await editor.GetCurrentCommentAsync();
                    Assert.True(await editor.ApplySyntaxHighlightAsync(),
                        "WebView2 не применил визуальную подсветку синтаксиса.");
                    var htmlAfterHighlight = await editor.GetCurrentCommentAsync();
                    Assert.Equal(htmlBeforeHighlight, htmlAfterHighlight,
                        "Подсветка синтаксиса изменила исходный HTML заметки.");
                    StringAssert.Contains(htmlAfterHighlight,
                        "    if value &gt; 0:\n        return \"ok\"",
                        "Подсветка синтаксиса повредила отступы или переводы строк.");
                    Assert.False(htmlAfterHighlight.Contains("token keyword"),
                        "Токены подсветки попали в сохраняемый HTML заметки.");

                    editor.LoadComment(
                        "static void test(CancellationToken token){" +
                        "<div style=\"text-align:left;margin-left:24px\">while(true){" +
                        "<div style=\"font-family:Consolas;margin-left:24px\">Task.Delay(100);</div>" +
                        "<div style=\"margin-left:24px\">if(token.IsCancellationRequested){" +
                        "<div style=\"font-family:Consolas;margin-left:24px\">token.ThrowIfCancellationRequested();</div>" +
                        "</div><div style=\"margin-left:24px\">}</div></div>" +
                        "<div style=\"margin-left:24px\">}</div><div>}</div>");
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("Task.Delay(100)"),
                        "Jodit не загрузил OneNote-HTML для проверки отступов.");
                    await editor.SimulateSelectedCodeBlockAsync("csharp");
                    await WaitUntilAsync(async () =>
                    {
                        var value = await editor.GetCurrentCommentAsync();
                        return value.Contains(
                            "static void test(CancellationToken token){\n" +
                            "    while(true){\n" +
                            "        Task.Delay(100);\n" +
                            "        if(token.IsCancellationRequested){\n" +
                            "            token.ThrowIfCancellationRequested();\n" +
                            "        }\n" +
                            "    }\n" +
                            "}");
                    }, "Код/C# потерял визуальные отступы OneNote-HTML.");

                    var clipboardHtml = await editor.BuildCodeClipboardHtmlAsync(
                        "def calculate(value):\n" +
                        "    if value > 0:\n" +
                        "        return \"ok\"",
                        "python");
                    StringAssert.Contains(clipboardHtml, "<br>");
                    StringAssert.Contains(clipboardHtml,
                        "&nbsp;&nbsp;&nbsp;&nbsp;");
                    StringAssert.Contains(clipboardHtml, "color:#0000ff");
                    StringAssert.Contains(clipboardHtml, "font-family:Consolas");
                    Assert.False(clipboardHtml.Contains("class=\"token"),
                        "В HTML-буфер попали внешние классы Prism вместо inline-стилей.");

                    editor.LoadComment("<p>Сессия A</p>");
                    await editor.SimulateMixedPasteAsync(
                        string.Empty, " изменение", string.Empty,
                        "image/png", "unused.png", "text");
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("изменение"),
                        "Jodit не восстановил тестовое изменение после проверки подсветки.");

                    var sessionHtml = await editor.GetCurrentCommentAsync();
                    var session = await editor.CaptureEditingSessionAsync();
                    Assert.True(!string.IsNullOrWhiteSpace(session));

                    editor.LoadComment("<p>Сессия B</p>");
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("Сессия B"),
                        "Jodit не переключился на вторую сессию.");
                    await editor.LoadEditingSessionAsync(sessionHtml, session);
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("изменение"),
                        "Jodit не восстановил содержимое первой сессии.");

                    await editor.SimulateHistoryCommandAsync("undo");
                    await editor.SimulateHistoryCommandAsync("undo");
                    await WaitUntilAsync(async () =>
                        !(await editor.GetCurrentCommentAsync()).Contains("изменение"),
                        "Jodit не восстановил Undo первой сессии.");

                    var redoHtml = await editor.GetCurrentCommentAsync();
                    var redoSession = await editor.CaptureEditingSessionAsync();
                    editor.LoadComment("<p>Сессия B после Undo</p>");
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("Сессия B после Undo"),
                        "Jodit не переключился после Undo.");
                    await editor.LoadEditingSessionAsync(redoHtml, redoSession);
                    await WaitUntilAsync(async () =>
                        !(await editor.GetCurrentCommentAsync()).Contains("изменение"),
                        "Jodit не восстановил сессию с доступным Redo.");

                    await editor.SimulateHistoryCommandAsync("redo");
                    await editor.SimulateHistoryCommandAsync("redo");
                    await WaitUntilAsync(async () =>
                        (await editor.GetCurrentCommentAsync()).Contains("изменение"),
                        "Jodit не восстановил Redo первой сессии.");
                }
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        private static async Task AssertExternalUrlPasteAsync(JoditCommentControl editor)
        {
            const string address = "https://example.test/browse/ISSUE-1411";
            await SelectPlaceholderAsync("<p>X</p>");
            await editor.SimulateLinkPasteAsync(string.Empty, address);
            var linked = await editor.GetCurrentCommentAsync();
            Assert.True(linked.Contains("<a href=\"" + address + "\">" + address + "</a>"), linked);

            string activated = null;
            Action<string> onLink = target => activated = target;
            editor.LinkActivated += onLink;
            try
            {
                await editor.SimulateFirstLinkClickAsync();
                await WaitUntilAsync(() => activated == address, "Вставленная ссылка не открывает исходный адрес.");
            }
            finally { editor.LinkActivated -= onLink; }

            await SelectPlaceholderAsync("<p>X</p>");
            await editor.SimulateLinkPasteAsync(string.Empty, "  http://example.test/?a=1&b=2\r\n");
            var query = await editor.GetCurrentCommentAsync();
            Assert.True(query.Contains("<a href=\"http://example.test/?a=1&amp;b=2\">" +
                "http://example.test/?a=1&amp;b=2</a>"), query);

            const string emptyNote = "<p><br></p>";
            var urlLink = "<a href=\"" + address + "\">" + address + "</a>";
            foreach (var clipboard in new[]
            {
                (Html: string.Empty, Text: "\r\n" + address + "\r\n"),
                (Html: string.Empty, Text: "\r\n\u200B" + address + "\u200E\r\n"),
                (Html: "<p><span class=\"docsets-pasted-plain\"><br></span></p>" +
                       "<p><span class=\"docsets-pasted-plain\">" + address + "</span></p>" + emptyNote,
                    Text: "\r\n" + address + "\r\n")
            })
            {
                editor.LoadComment(emptyNote);
                await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == emptyNote,
                    "Jodit не загрузил пустую заметку.");
                await editor.SimulateLinkPasteAsync(clipboard.Html, clipboard.Text);
                var pasted = await editor.GetCurrentCommentAsync();
                Assert.True(pasted.Contains(urlLink), "URL в пустой заметке остался текстом. Получено: " + pasted);
            }

            await SelectPlaceholderAsync("<p>X</p>");
            var formatted = "<a href=\"" + address + "\"><strong>Задача</strong></a>";
            await editor.SimulateLinkPasteAsync(formatted, address);
            Assert.True((await editor.GetCurrentCommentAsync()).Contains(formatted),
                "Форматированная вставка заменила подпись или оформление ссылки.");

            await SelectPlaceholderAsync("<p>X</p>");
            await editor.SimulateMixedPasteAsync(string.Empty, address, string.Empty, "image/png", "unused.png", "text");
            var plain = await editor.GetCurrentCommentAsync();
            Assert.True(plain.Contains(address) && !plain.Contains("<a "), plain);

            await SelectPlaceholderAsync("<pre><code>X</code></pre>");
            await editor.SimulateLinkPasteAsync(string.Empty, address);
            var code = await editor.GetCurrentCommentAsync();
            Assert.True(code.Contains(address) && !code.Contains("<a "), code);

            await SelectPlaceholderAsync("<p>X</p>");
            await editor.SimulateLinkPasteAsync(string.Empty, "См. " + address);
            var sentence = await editor.GetCurrentCommentAsync();
            Assert.True(sentence.Contains("См. " + address) && !sentence.Contains("<a "), sentence);

            async Task SelectPlaceholderAsync(string html)
            {
                editor.LoadComment(html);
                await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == html,
                    "Jodit не загрузил текст для теста вставки ссылки.");
                await editor.SetTestSelectionAsync(0, 1);
            }
        }

        private static async Task AssertOutliningAsync(JoditCommentControl editor)
        {
            await AssertOutlineContextMenuAsync(editor);
            await AssertOutlineFromMenuAsync(editor,
                "<p>One</p><p>Two</p><p>Three</p><p>Four</p><p>Five</p>",
                "<p>Two</p><p>Three</p><p>Four</p>");
            await AssertOutlineFromMenuAsync(editor,
                "<p>One<br><strong>Two<br>Three</strong><br>Four<br>Five</p>",
                "<p><strong>Two<br>Three</strong><br>Four</p>");
            await AssertOutlineFromMenuAsync(editor,
                "<div>One<br>Two<br>Three<br>Four<br>Five</div>",
                "<div>Two<br>Three<br>Four</div>", tail: "<div>Five</div>");
            await AssertOutlineFromMenuAsync(editor,
                "<div class=\"lines\"><div>One</div><div>Two</div><div>Three</div><div>Four</div><div>Five</div></div>",
                "<div>Two</div><div>Three</div><div>Four</div>",
                prefix: "<div class=\"lines\">", tail: "<div>Five</div></div>");
            await AssertOutlineFromMenuAsync(editor,
                "<p><strong>Zero<br>One<br>Two</strong><br>Three<br>Four<br>Five</p>",
                "<p><strong>Two</strong><br>Three<br>Four</p>",
                "<p><strong>Zero</strong></p>", "<strong>One</strong>", 5);
            await AssertObjectOutliningAsync(editor);

            const string text = "<p>Outer</p><p><strong>Inner</strong></p><p id=\"nested-target\">Body</p><p>After</p>";
            editor.LoadComment(text);
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()).Contains("After"),
                "Jodit не загрузил текст для секций.");
            var original = await editor.GetCurrentCommentAsync();
            await editor.SetTestSelectionAsync(0, 14);
            await editor.SimulateOutlineKeyAsync("H");
            var outer = await editor.GetCurrentCommentAsync();
            Assert.True(outer.StartsWith("<details", StringComparison.Ordinal) &&
                outer.Contains(">Outer</summary>") && outer.EndsWith("</details><p>After</p>", StringComparison.Ordinal), outer);
            editor.ExecuteEditorCommand("undo");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == original,
                "Undo не отменил создание секции.");
            editor.ExecuteEditorCommand("redo");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == outer,
                "Redo не восстановил секцию.");

            await editor.SetTestSelectionAsync(6, 8);
            await editor.SimulateOutlineKeyAsync("H");
            var nested = await editor.GetCurrentCommentAsync();
            Assert.Equal(2, nested.Split(new[] { "<details" }, StringSplitOptions.None).Length - 1);
            Assert.True(nested.Contains("><strong>Inner</strong></summary>"), nested);
            await editor.SimulateOutlineKeyAsync("A");
            Assert.Equal(2, await editor.GetFoldedSectionCountAsync());
            Assert.Equal(nested, await editor.GetCurrentCommentAsync());
            await editor.ScrollToAnchorAsync("nested-target");
            Assert.Equal(0, await editor.GetFoldedSectionCountAsync());
            Assert.Equal("Body", await editor.GetSelectedTextAsync());

            await editor.SimulateOutlineKeyAsync("M");
            Assert.Equal(1, await editor.GetFoldedSectionCountAsync());
            editor.HighlightSearchMatch("Body", 0);
            await WaitUntilAsync(async () => await editor.GetFoldedSectionCountAsync() == 0,
                "Поиск не раскрыл вложенную секцию.");
            await editor.ScrollToAnchorAsync("nested-target");
            await editor.SimulateOutlineKeyAsync("U");
            var unwrapped = await editor.GetCurrentCommentAsync();
            Assert.Equal(1, unwrapped.Split(new[] { "<details" }, StringSplitOptions.None).Length - 1);
            Assert.True(unwrapped.Contains("<p><strong>Inner</strong></p><p id=\"nested-target\">Body</p>"), unwrapped);
            await editor.SimulateOutlineKeyAsync("A");
            editor.ExecuteEditorCommand("undo");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == nested,
                "Undo не восстановил вложенную секцию после сворачивания.");
            editor.ExecuteEditorCommand("redo");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == unwrapped,
                "Redo не развернул секцию обратно в текст.");
            await editor.SimulateOutlineKeyAsync("X");
            Assert.Equal(0, await editor.GetFoldedSectionCountAsync());
        }

        private static async Task AssertOutlineContextMenuAsync(JoditCommentControl editor)
        {
            const string text = "<p>Context title</p><p>Context body</p>";
            editor.LoadComment(text);
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == text,
                "Jodit не загрузил текст для проверки контекстного меню.");
            await editor.SetTestSelectionAsync(1, "ontext titleContext bod".Length);
            var createMenu = await editor.ReadNativeOutlineMenuAsync();
            Assert.True(createMenu.Contains("Создать секцию (Ctrl+M, Ctrl+H)") && createMenu.Count == 1,
                string.Join(", ", createMenu));
            await editor.InvokeOutlineContextCommandAsync("create");
            var section = await editor.GetCurrentCommentAsync();
            Assert.True(section.Contains(">Context title</summary>"), section);

            await editor.SetTestSelectionAsync("Context titleContext ".Length, "body".Length);
            var sectionMenu = await editor.ReadNativeOutlineMenuAsync();
            Assert.True(sectionMenu.Contains("Удалить секцию (Ctrl+M, Ctrl+U)") &&
                sectionMenu.Contains("Свернуть всё (Ctrl+M, Ctrl+A)"), string.Join(", ", sectionMenu));
            await editor.InvokeOutlineContextCommandAsync("unwrap");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == text,
                "Команда контекстного меню не удалила секцию.");
        }

        private static async Task AssertObjectOutliningAsync(JoditCommentControl editor)
        {
            const string firstTable = "<table><tbody><tr><td>First</td><td>Cell</td></tr></tbody></table>";
            const string secondTable = "<table><tbody><tr><td>Second</td></tr></tbody></table>";
            const string code = "<pre><code>line1\nline2</code></pre>";
            const string original = "<p>Before</p>" + firstTable + secondTable + code + "<p>After</p>";
            editor.LoadComment(original);
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == original,
                "Jodit не загрузил таблицы и блок кода для проверки секций.");

            await editor.SetTestSelectionAsync("BeforeFi".Length);
            Assert.True(await editor.ClickCreateOutlineMenuItemAsync());
            var first = await editor.GetCurrentCommentAsync();
            Assert.True(first.StartsWith("<p>Before</p><details", StringComparison.Ordinal) &&
                first.Contains(">Таблица-1</summary><div data-docsets-section-body=\"\">" + firstTable + "</div></details>") &&
                first.EndsWith(secondTable + code + "<p>After</p>", StringComparison.Ordinal), first);

            await editor.SetTestSelectionAsync("BeforeТаблица-1FirstCellSe".Length);
            await editor.SimulateOutlineKeyAsync("H");
            var second = await editor.GetCurrentCommentAsync();
            Assert.True(second.Contains(">Таблица-2</summary><div data-docsets-section-body=\"\">" + secondTable +
                "</div></details>"), second);

            await editor.SetTestSelectionAsync("BeforeТаблица-1FirstCellТаблица-2Secondli".Length);
            await editor.SimulateOutlineKeyAsync("H");
            var created = await editor.GetCurrentCommentAsync();
            Assert.True(created.Contains(">Блок кода</summary><div data-docsets-section-body=\"\">" + code +
                "</div></details><p>After</p>"), created);
            editor.ExecuteEditorCommand("undo");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == second,
                "Undo не отменил создание секции для блока кода.");
            editor.ExecuteEditorCommand("redo");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == created,
                "Redo не восстановил секцию для блока кода.");

            await editor.SimulateOutlineKeyAsync("M");
            Assert.Equal(1, await editor.GetFoldedSectionCountAsync());
            await editor.SimulateOutlineKeyAsync("U");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == second,
                "После удаления секции блок кода должен остаться без добавленного заголовка.");
            editor.ExecuteEditorCommand("undo");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == created,
                "Undo не восстановил удалённую секцию для блока кода.");

            var edited = created.Replace(">Блок кода</summary>", "><strong>Пример цикла</strong></summary>");
            editor.LoadComment(edited);
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == edited,
                "Jodit не загрузил секцию с изменённым заголовком.");
            await editor.SetTestSelectionAsync("BeforeТаблица-1FirstCellТаблица-2SecondПр".Length);
            await editor.SimulateOutlineKeyAsync("U");
            var withTitle = second.Replace(code, "<p><strong>Пример цикла</strong></p>" + code);
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == withTitle,
                "После удаления секции изменённый заголовок должен остаться с форматированием.");
            editor.ExecuteEditorCommand("undo");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == edited,
                "Undo не восстановил секцию с изменённым заголовком.");

            var legacy = created.Replace(" data-docsets-section-default-title=\"Блок кода\"", "");
            editor.LoadComment(legacy);
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == legacy,
                "Jodit не загрузил секцию старого формата.");
            await editor.SetTestSelectionAsync("BeforeТаблица-1FirstCellТаблица-2SecondБл".Length);
            await editor.SimulateOutlineKeyAsync("U");
            var withLegacyTitle = second.Replace(code, "<p>Блок кода</p>" + code);
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == withLegacyTitle,
                "После удаления секции старого формата заголовок должен остаться в заметке.");
        }

        private static async Task AssertOutlineFromMenuAsync(JoditCommentControl editor, string html, string body,
            string prefix = "", string title = "One", int start = 0, string tail = "<p>Five</p>")
        {
            editor.LoadComment(html);
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == html,
                "Jodit не загрузил строки для проверки меню секций.");
            await editor.SetTestSelectionAsync(start, "OneTwoThreeFour".Length - (start > 0 ? 1 : 0));
            Assert.True(await editor.ClickCreateOutlineMenuItemAsync(), "Команда создания секции не найдена в меню.");
            var section = await editor.GetCurrentCommentAsync();
            Assert.True(section.StartsWith(prefix + "<details", StringComparison.Ordinal) &&
                section.Contains(">" + title + "</summary>") &&
                section.EndsWith(">" + body + "</div></details>" + tail, StringComparison.Ordinal), section);
            editor.ExecuteEditorCommand("undo");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()) == html,
                "Undo не восстановил исходные пять строк.");
        }

        private static async Task AssertAttachmentAsync(JoditCommentControl editor, AssetStorageService storage,
            string assetDirectory, string name, byte[] expected, bool drop)
        {
            editor.LoadComment("<p>Вложение</p>");
            await WaitUntilAsync(async () => (await editor.GetCurrentCommentAsync()).Contains("Вложение"),
                "Jodit не загрузил заметку для вставки файла.");
            await editor.SetTestSelectionAsync(8);
            Assert.True(await editor.SimulateAttachmentAsync(name, expected, drop));
            string saved = null;
            await WaitUntilAsync(async () =>
            {
                var html = await editor.GetCurrentCommentAsync();
                saved = storage.FindReferences(html).FirstOrDefault(reference => reference.EndsWith(name, StringComparison.Ordinal));
                return saved != null && !html.Contains("data-docsets-file-request");
            }, "Jodit не вставил карточку вложения.");
            var fullPath = storage.ResolveAssetPath(Path.GetDirectoryName(assetDirectory), saved);
            CollectionAssert.AreEqual(expected, File.ReadAllBytes(fullPath));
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

        private static int CountOccurrences(string value, string marker)
        {
            var count = 0;
            var offset = 0;
            while (!string.IsNullOrEmpty(value) &&
                   (offset = value.IndexOf(marker, offset, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                count++;
                offset += marker.Length;
            }
            return count;
        }
    }
}
