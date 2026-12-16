using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DocSets
{
    /// <summary>
    /// Общий WebView2-хост HTML-редакторов DocSets.
    /// </summary>
    public abstract class HtmlWebEditorCommentControl : UserControl
    {
        private const string AssetHostPrefix = "https://docsets.assets/";
        private const int MaximumAttachmentBytes = 32 * 1024 * 1024;
        private static readonly TimeSpan WebViewInitializationTimeout = TimeSpan.FromSeconds(20);
        private readonly WebView2 webView = new WebView2 { Dock = DockStyle.Fill, AllowExternalDrop = true };
        private readonly Label status = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "Инициализация редактора…"
        };
        private readonly string editorHostPrefix;
        private readonly string editorHost;
        private readonly string editorName;
        private readonly string defaultProfileName;
        private readonly string webViewUserDataFolder;
        private bool ready;
        private bool loading;
        private string pendingHtml = string.Empty;
        private string pendingEditingSession;
        private string cachedHtml = string.Empty;
        private string assetDirectory = string.Empty;
        private string linkNodeId = string.Empty;
        private string initializationStage = "created";
        private bool focusWhenReady;
        private bool toolbarVisible = true;
        private bool _noteCodeNavigationEnabled;
        private CoreWebView2ContextMenuItem _outlineContextMenu;
        private string noteTagStylesJson = "[]";

        public event EventHandler CommentChanged;
        public event EventHandler EditingCompleted;
        public event EventHandler SaveRequested;
        public event Action<bool> SaveStateChanged;
        public event Action<string> LinkActivated;
        public event Action<string> NoteCodeNavigationRequested;
        public event Func<IReadOnlyList<string>, Task<IReadOnlyList<string>>> NoteCodeNamesRequested;
        public Func<string, DocumentLink, Task<DocumentLink>> ResolveLinkTargetAsync { get; set; }
        public event Action<string> ExternalSymbolDropRequested;
        public event Action<string, string, string, string> ImageInsertionRequested;
        public event Func<byte[], string, Task<string>> FileAttachmentSaveRequested;
        public event Action<byte[], string, int, int> MetafileInsertionRequested;
        public event Action<string, string, string, int, int> MetafilePreviewRequested;

        protected HtmlWebEditorCommentControl(
            string hostPrefix,
            string name,
            string profileName,
            string userDataFolder)
        {
            editorHostPrefix = hostPrefix;
            editorHost = new Uri(hostPrefix).Host;
            editorName = name;
            defaultProfileName = profileName;
            status.Text = "Инициализация " + editorName + "…";
            webViewUserDataFolder = userDataFolder;
            Dock = DockStyle.Fill;
            TabStop = true;
            webView.TabStop = true;
            Controls.Add(status);
            Controls.Add(webView);
            webView.Visible = false;
            HandleCreated += OnHandleCreated;
        }

        public string CommentText => cachedHtml ?? string.Empty;
        internal bool IsReady => ready;
        internal string InitializationStage => initializationStage;

        internal Task<ExternalDropTestResult> SimulateExternalTextDropAsync(string value)
            => WebEditorExternalDropBridge.SimulateAsync(webView.CoreWebView2, value);

        internal Task SetTestSelectionAsync(int textOffset)
            => webView.ExecuteScriptAsync("window.docsetsSetTestSelection(" + Math.Max(0, textOffset) + ")");

        internal Task SetTestSelectionAsync(int textOffset, int length)
            => webView.ExecuteScriptAsync("window.docsetsSetTestSelection(" + Math.Max(0, textOffset) + "," +
                Math.Max(0, length) + ")");

        internal async Task<string> SimulateCreateAnchorAsync()
        {
            var result = await webView.ExecuteScriptAsync("window.docsetsCreateAnchor && window.docsetsCreateAnchor()");
            var value = JObject.Parse(result);
            return (string)value["id"] ?? string.Empty;
        }

        internal async Task<string> GetSelectedTextAsync()
        {
            var result = await webView.ExecuteScriptAsync("String(window.getSelection ? window.getSelection() : '')");
            return JsonConvert.DeserializeObject<string>(result) ?? string.Empty;
        }

        internal async Task<string> GetFirstLinkFontFamilyAsync()
        {
            var result = await webView.ExecuteScriptAsync("(() => { " +
                "const link = document.querySelector('.jodit-wysiwyg a[href]'); " +
                "return link ? getComputedStyle(link).fontFamily : ''; })()");
            return JsonConvert.DeserializeObject<string>(result) ?? string.Empty;
        }

        internal Task SimulateImageInsertionAsync(string base64, string mime, string name)
            => webView.ExecuteScriptAsync("window.docsetsTestInsertImage(" +
                JsonConvert.SerializeObject(base64 ?? string.Empty) + "," +
                JsonConvert.SerializeObject(mime ?? "image/png") + "," +
                JsonConvert.SerializeObject(name ?? "test.png") + ")");

        internal async Task<string> GetTestIndentedSelectionTextAsync()
        {
            var result = await webView.ExecuteScriptAsync("window.docsetsTestIndentedSelectionText()");
            return JsonConvert.DeserializeObject<string>(result);
        }

        internal async Task<string> GetTestSelectionClipboardHtmlAsync()
        {
            var result = await webView.ExecuteScriptAsync("window.docsetsTestSelectionClipboardHtml()");
            return JsonConvert.DeserializeObject<string>(result);
        }

        internal Task SimulateIndentKeyAsync(bool reverse, bool undo = false, bool backspace = false)
            => webView.ExecuteScriptAsync("window.docsetsTestIndentKey(" +
                JsonConvert.SerializeObject(reverse) + "," + JsonConvert.SerializeObject(undo) + "," +
                JsonConvert.SerializeObject(backspace) + ")");

        internal Task SimulateLinkPasteAsync(string html, string text)
            => webView.ExecuteScriptAsync("window.docsetsTestLinkPaste(" +
                JsonConvert.SerializeObject(html) + "," + JsonConvert.SerializeObject(text) + ")");

        internal Task SimulateOutlineKeyAsync(string key)
            => webView.ExecuteScriptAsync("window.docsetsTestOutlineKey(" +
                JsonConvert.SerializeObject(key) + ")");

        internal async Task<bool> ClickCreateOutlineMenuItemAsync()
        {
            var value = await webView.ExecuteScriptAsync(
                "(() => { const toolbar = document.querySelector('.jodit-toolbar-button_outline button'); " +
                "if (!toolbar) return false; toolbar.click(); " +
                "const item = document.querySelector('.jodit-toolbar-button_create button'); " +
                "if (!item) return false; item.click(); return true; })()");
            return JsonConvert.DeserializeObject<bool>(value);
        }

        internal async Task<IReadOnlyList<string>> ReadNativeOutlineMenuAsync()
        {
            var core = webView.CoreWebView2;
            var requested = new TaskCompletionSource<CoreWebView2ContextMenuRequestedEventArgs>();
            CoreWebView2Deferral deferral = null;
            void Capture(object sender, CoreWebView2ContextMenuRequestedEventArgs args)
            {
                deferral = args.GetDeferral();
                requested.TrySetResult(args);
            }

            var point = JObject.Parse(await webView.ExecuteScriptAsync(
                "(() => { const rect = getSelection().getRangeAt(0).getClientRects()[0]; " +
                "return { x: rect.left + rect.width / 2, y: rect.top + rect.height / 2 }; })()"));
            point["button"] = "right";
            point["clickCount"] = 1;
            point["type"] = "mousePressed";
            core.ContextMenuRequested += Capture;
            try
            {
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", point.ToString(Formatting.None));
                point["type"] = "mouseReleased";
                await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", point.ToString(Formatting.None));
                var timeout = Task.Delay(TimeSpan.FromSeconds(5));
                if (await Task.WhenAny(requested.Task, timeout) != requested.Task)
                    return Array.Empty<string>();
                var args = await requested.Task;
                while (!timeout.IsCompleted)
                {
                    var menu = args.MenuItems.FirstOrDefault(item =>
                        item.Kind == CoreWebView2ContextMenuItemKind.Submenu && item.Label == "Секции");
                    if (menu != null)
                        return menu.Children.Where(item => item.IsEnabled).Select(item => item.Label).ToArray();
                    await Task.Delay(20);
                }
                return Array.Empty<string>();
            }
            finally
            {
                core.ContextMenuRequested -= Capture;
                if (requested.Task.Status == TaskStatus.RanToCompletion)
                    requested.Task.Result.Handled = true;
                deferral?.Complete();
            }
        }

        internal Task InvokeOutlineContextCommandAsync(string command)
            => RunOutlineContextCommandAsync(JsonConvert.SerializeObject(command));

        internal async Task<int> GetFoldedSectionCountAsync()
        {
            var value = await webView.ExecuteScriptAsync("window.docsetsTestFoldedSectionCount()");
            return JsonConvert.DeserializeObject<int>(value);
        }

        internal Task SimulateNoteCodeKeyAsync(bool pressed)
            => webView.ExecuteScriptAsync("window.docsetsTestNoteCodeKey(" +
                JsonConvert.SerializeObject(pressed) + ")");

        internal async Task<int> GetNoteCodeHighlightCountAsync()
        {
            var result = await webView.ExecuteScriptAsync("CSS.highlights.get('docsets-note-code')?.size || 0");
            return JsonConvert.DeserializeObject<int>(result);
        }

        internal Task<string> SimulateNoteCodeClickAsync(string name)
            => webView.ExecuteScriptAsync("window.docsetsTestNoteCodeClick(" +
                JsonConvert.SerializeObject(name) + ")");

        internal Task<string> GetNoteCodeTestStateAsync()
            => webView.ExecuteScriptAsync("window.docsetsTestNoteCodeState()");

        internal async Task<bool> SimulateAttachmentAsync(string name, byte[] bytes, bool drop)
        {
            var result = await webView.ExecuteScriptAsync("window.docsetsTestAttachment(" +
                JsonConvert.SerializeObject(name) + "," + JsonConvert.SerializeObject(Convert.ToBase64String(bytes)) +
                "," + JsonConvert.SerializeObject(drop) + ")");
            return result == "true";
        }

        internal Task SimulateMixedPasteAsync(
            string html, string text, string base64, string mime, string name, string choice)
            => webView.ExecuteScriptAsync("window.docsetsTestMixedPaste(" +
                JsonConvert.SerializeObject(html ?? string.Empty) + "," +
                JsonConvert.SerializeObject(text ?? string.Empty) + "," +
                JsonConvert.SerializeObject(base64 ?? string.Empty) + "," +
                JsonConvert.SerializeObject(mime ?? "image/png") + "," +
                JsonConvert.SerializeObject(name ?? "clipboard.png") + "," +
                JsonConvert.SerializeObject(choice ?? "formatted") + ")");

        internal Task SimulatePlainTextCodePasteAsync(string text, string language)
            => webView.ExecuteScriptAsync("window.docsetsTestPasteAndCode(" +
                JsonConvert.SerializeObject(text ?? string.Empty) + "," +
                JsonConvert.SerializeObject(language ?? "plaintext") + ")");

        internal Task SimulateSelectedCodeBlockAsync(string language)
            => webView.ExecuteScriptAsync("window.docsetsTestSelectAllAndCode(" +
                JsonConvert.SerializeObject(language ?? "plaintext") + ")");

        internal async Task<bool> ApplySyntaxHighlightAsync()
        {
            var result = await webView.ExecuteScriptAsync(
                "window.docsetsApplySyntaxHighlight && window.docsetsApplySyntaxHighlight()");
            return string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
        }

        internal async Task<string> BuildCodeClipboardHtmlAsync(string source, string language)
        {
            var result = await webView.ExecuteScriptAsync(
                "window.docsetsBuildCodeClipboardHtml(" +
                JsonConvert.SerializeObject(source ?? string.Empty) + "," +
                JsonConvert.SerializeObject(language ?? "plaintext") + ")");
            return JsonConvert.DeserializeObject<string>(result) ?? string.Empty;
        }

        internal async Task<bool> IsToolbarVisibleAsync()
        {
            var result = await webView.ExecuteScriptAsync(
                "window.docsetsIsToolbarVisible && window.docsetsIsToolbarVisible()");
            return string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
        }

        internal async Task<bool> AreImagesLoadedAsync()
        {
            var result = await webView.ExecuteScriptAsync(
                "Array.from(document.querySelectorAll('.jodit-wysiwyg img')).every(" +
                "image => image.complete && image.naturalWidth > 0)");
            return string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
        }

        internal Task SimulateHistoryCommandAsync(string command)
            => webView.ExecuteScriptAsync("window.docsetsTestHistoryCommand(" +
                JsonConvert.SerializeObject(command ?? "undo") + ")");

        internal Task SimulateFirstLinkClickAsync()
            => webView.ExecuteScriptAsync(
                "(() => { const link = document.querySelector('.jodit-wysiwyg a[href]'); " +
                "if (!link) return false; link.dispatchEvent(new MouseEvent('click', " +
                "{ bubbles:true, cancelable:true })); return true; })()");

        internal async Task<bool> SimulateRemoveFirstLinkAsync()
        {
            var result = await webView.ExecuteScriptAsync(
                "(() => { const link = document.querySelector('.jodit-wysiwyg a[href]'); " +
                "if (!link) return false; link.dispatchEvent(new MouseEvent('contextmenu', { bubbles:true })); " +
                "const data = window.docsetsReadContextLink(); " +
                "return !!data && window.docsetsUpdateContextLink(data.href, null, data.caption, null); })()");
            return JsonConvert.DeserializeObject<bool>(result);
        }

        internal Task SimulateFirstNoteTagClickAsync()
            => webView.ExecuteScriptAsync(
                "(() => { const icon = document.querySelector('.jodit-wysiwyg .docsets-note-tag-icon'); " +
                "if (!icon) return false; icon.dispatchEvent(new MouseEvent('click', " +
                "{ bubbles:true, cancelable:true })); return true; })()");

        internal Task SimulateNoteTagToolbarToggleAsync(string styleId, int offset, int length)
            => webView.ExecuteScriptAsync("window.docsetsTestToggleNoteTag(" +
                JsonConvert.SerializeObject(styleId ?? string.Empty) + "," + Math.Max(0, offset) + "," +
                Math.Max(0, length) + ")");

        internal async Task<bool> IsNoteTagCheckedAsync(string styleId, int offset, int length)
        {
            var result = await webView.ExecuteScriptAsync("window.docsetsTestIsNoteTagChecked(" +
                JsonConvert.SerializeObject(styleId ?? string.Empty) + "," + Math.Max(0, offset) + "," +
                Math.Max(0, length) + ")");
            return string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
        }

        internal Task SimulateBackspaceAtFirstNoteTagAsync()
            => webView.ExecuteScriptAsync(
                "window.docsetsTestBackspaceAtFirstNoteTag && window.docsetsTestBackspaceAtFirstNoteTag()");

        internal Task OpenNoteTagsMenuAsync(int offset, int length)
            => webView.ExecuteScriptAsync("window.docsetsTestOpenNoteTagsMenu(" +
                Math.Max(0, offset) + "," + Math.Max(0, length) + ")");

        internal async Task<bool> IsNoteTagCheckedInMenuAsync(string styleId)
        {
            var result = await webView.ExecuteScriptAsync("window.docsetsTestMenuStyleChecked(" +
                JsonConvert.SerializeObject(styleId ?? string.Empty) + ")");
            return string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
        }

        internal Task ClickNoteTagInMenuAsync(string styleId)
            => webView.ExecuteScriptAsync("window.docsetsTestClickMenuStyle(" +
                JsonConvert.SerializeObject(styleId ?? string.Empty) + ")");

        internal Task SimulateBackspaceAtNestedNoteTagAsync()
            => webView.ExecuteScriptAsync(
                "window.docsetsTestBackspaceAtNestedNoteTag && window.docsetsTestBackspaceAtNestedNoteTag()");

        internal async Task<bool> IsCaretInsideRemainingNoteTagAsync()
        {
            var result = await webView.ExecuteScriptAsync(
                "window.docsetsTestCaretInsideRemainingNoteTag && " +
                "window.docsetsTestCaretInsideRemainingNoteTag()");
            return string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
        }

        internal async Task<bool> IsNoteTagsToolbarNextToCodeAsync()
        {
            var result = await webView.ExecuteScriptAsync(
                "(() => { const toolbar = document.querySelector('.jodit-toolbar-editor-collection'); " +
                "if (!toolbar) return false; " +
                "const code = toolbar.querySelector(" +
                "'.jodit-toolbar-button_codeLanguage, .jodit-toolbar-button_codelanguage'); " +
                "const tags = toolbar.querySelector(" +
                "'.jodit-toolbar-button_noteTags, .jodit-toolbar-button_notetags'); " +
                "return !!code && code.nextElementSibling === tags; })()");
            return string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
        }

        internal async Task<bool> HasFirstNoteTagIconAsync()
        {
            var result = await webView.ExecuteScriptAsync(
                "(() => { const icon = document.querySelector(" +
                "'.jodit-wysiwyg .docsets-note-tag > .docsets-note-tag-icon'); " +
                "if (!icon || !(icon.textContent || '').trim()) return false; " +
                "const style = getComputedStyle(icon); const rect = icon.getBoundingClientRect(); " +
                "return style.display !== 'none' && style.visibility !== 'hidden' && " +
                "Number(style.opacity || 1) > 0 && rect.width > 0 && rect.height > 0; })()");
            return string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
        }

        public async Task ScrollToAnchorAsync(string anchor)
        {
            if (!ready || webView.CoreWebView2 == null || string.IsNullOrWhiteSpace(anchor)) return;
            await webView.ExecuteScriptAsync(
                "(() => { const target = document.getElementById(" +
                JsonConvert.SerializeObject(anchor) +
                "); if (!target) return false; " +
                "window.docsetsRevealOutline && window.docsetsRevealOutline(target); " +
                "const editable = target.closest('.jodit-wysiwyg') || " +
                "document.querySelector('.jodit-wysiwyg'); " +
                "if (editable) editable.focus(); " +
                "const end = Array.from(document.querySelectorAll('[data-docsets-anchor-end]')).find(" +
                "item => item.getAttribute('data-docsets-anchor-end') === " + JsonConvert.SerializeObject(anchor) + "); " +
                "const range = document.createRange(); " +
                "if (end) { range.setStartAfter(target); range.setEndBefore(end); " +
                "if (!range.toString().replace(/\\u200b/g, '').length) range.collapse(true); } " +
                "else { range.selectNodeContents(target); " +
                "if (!range.toString().replace(/\\u200b/g, '').length) range.collapse(true); } " +
                "const selection = window.getSelection(); selection.removeAllRanges(); selection.addRange(range); " +
                "target.scrollIntoView({block:'center'}); return true; })()");
        }

        internal async Task<bool> IsCaretAtAnchorStartAsync(string anchor)
        {
            if (!ready || webView.CoreWebView2 == null || string.IsNullOrWhiteSpace(anchor)) return false;
            var result = await webView.ExecuteScriptAsync(
                "(() => { const target = document.getElementById(" +
                JsonConvert.SerializeObject(anchor) +
                "); const selection = window.getSelection(); if (!target || !selection || " +
                "selection.rangeCount !== 1) return false; const range = selection.getRangeAt(0); " +
                "if (!range.collapsed) return false; " +
                "if (range.startOffset === 0 && (range.startContainer === target || " +
                "target.contains(range.startContainer))) return true; " +
                "const parent = target.parentNode; return range.startContainer === parent && " +
                "range.startOffset === Array.prototype.indexOf.call(parent.childNodes, target) + 1; })()");
            return string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
        }

        public async Task<string> CaptureEditingSessionAsync()
        {
            if (!ready || webView.CoreWebView2 == null) return null;
            try
            {
                var json = await webView.ExecuteScriptAsync(
                    "window.docsetsExportSession && window.docsetsExportSession()");
                return string.IsNullOrWhiteSpace(json) || string.Equals(json, "null", StringComparison.Ordinal)
                    ? null
                    : json;
            }
            catch (Exception exception)
            {
                DocSetsLog.Current.Error("Заметки",
                    "Не удалось сохранить сессию " + editorName + ".", exception);
                return null;
            }
        }

        public async Task LoadEditingSessionAsync(string value, string session)
        {
            pendingHtml = value ?? string.Empty;
            cachedHtml = pendingHtml;
            pendingEditingSession = session;
            SetSaveEnabled(false);
            if (ready) await SetEditorSessionAsync(pendingHtml, pendingEditingSession);
        }

        public async Task<string> GetCurrentCommentAsync()
        {
            if (!ready || webView.CoreWebView2 == null) return CommentText;
            try
            {
                var json = await webView.ExecuteScriptAsync("window.docsetsGetHtml()");
                var value = JsonConvert.DeserializeObject<string>(json);
                if (value != null) cachedHtml = value;
            }
            catch (Exception exception)
            {
                DocSetsLog.Current.Error("Заметки", "Не удалось получить HTML из " + editorName + ".", exception);
            }
            return CommentText;
        }

        public void SetAssetDirectory(string value)
        {
            assetDirectory = value ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(assetDirectory)) Directory.CreateDirectory(assetDirectory);
        }

        public void SetLinkNodeId(string value) => linkNodeId = value ?? string.Empty;

        public void SetNoteCodeNavigationEnabled(bool enabled)
        {
            _noteCodeNavigationEnabled = enabled;
            if (ready) ApplyNoteCodeNavigation();
        }

        private void ApplyNoteCodeNavigation()
        {
            _ = webView.ExecuteScriptAsync("window.docsetsSetNoteCodeNavigation(" +
                (_noteCodeNavigationEnabled ? "true" : "false") + ")");
        }

        private async Task HighlightNoteCodeAsync(int request, IReadOnlyList<string> names)
        {
            var lookup = NoteCodeNamesRequested;
            if (!_noteCodeNavigationEnabled || lookup == null) return;
            var note = linkNodeId;
            try
            {
                var matches = await lookup(names);
                if (!IsDisposed && ready && note == linkNodeId)
                    await webView.ExecuteScriptAsync("window.docsetsHighlightNoteCode(" +
                        request + "," + JsonConvert.SerializeObject(matches) + ")");
            }
            catch (Exception exception)
            {
                DocSetsLog.Current.Error("Ссылки", "Не удалось подсветить имена символов.", exception);
            }
        }

        public void LoadComment(string value)
        {
            pendingHtml = value ?? string.Empty;
            pendingEditingSession = null;
            cachedHtml = pendingHtml;
            SetSaveEnabled(false);
            if (ready) _ = SetEditorHtmlAsync(pendingHtml);
        }

        public void SetNoteTagStyles(IEnumerable<NoteTagStyle> styles)
        {
            noteTagStylesJson = JsonConvert.SerializeObject(
                (styles ?? Enumerable.Empty<NoteTagStyle>()).Where(style => style != null)
                .Select(style => style.Clone()).ToList());
            if (ready && webView.CoreWebView2 != null) _ = SetEditorNoteTagStylesAsync();
        }

        public void SetSaveEnabled(bool enabled) => SaveStateChanged?.Invoke(enabled);

        public void SetToolbarVisible(bool visible)
        {
            toolbarVisible = visible;
            if (ready && webView.CoreWebView2 != null)
                _ = SetEditorToolbarVisibleAsync();
        }

        public void ExecuteEditorCommand(string command)
        {
            if (!ready || webView.CoreWebView2 == null || string.IsNullOrWhiteSpace(command)) return;
            _ = webView.ExecuteScriptAsync("window.docsetsExecCommand && window.docsetsExecCommand(" +
                JsonConvert.SerializeObject(command) + ")");
        }

        public void CompleteImage(string assetReference, string requestId)
        {
            if (!ready || string.IsNullOrWhiteSpace(requestId) || string.IsNullOrWhiteSpace(assetReference)) return;
            var url = assetReference.StartsWith("asset:", StringComparison.OrdinalIgnoreCase)
                ? AssetHostPrefix + assetReference.Substring(6).TrimStart('/')
                : assetReference;
            _ = webView.ExecuteScriptAsync("window.docsetsCompleteImage(" +
                JsonConvert.SerializeObject(requestId) + "," + JsonConvert.SerializeObject(url) + ")");
        }

        public void InsertMetafile(string html)
        {
            if (!ready || string.IsNullOrWhiteSpace(html)) return;
            _ = webView.ExecuteScriptAsync("window.docsetsInsertMetafile(" +
                JsonConvert.SerializeObject(html) + ")");
        }

        public void CompleteMetafilePreview(string assetId, string previewReference, int width, int height)
        {
            if (!ready || string.IsNullOrWhiteSpace(assetId) || string.IsNullOrWhiteSpace(previewReference)) return;
            var url = previewReference.StartsWith("asset:", StringComparison.OrdinalIgnoreCase)
                ? AssetHostPrefix + previewReference.Substring(6).TrimStart('/')
                : previewReference;
            _ = webView.ExecuteScriptAsync("window.docsetsCompleteMetafilePreview(" +
                JsonConvert.SerializeObject(assetId) + "," + JsonConvert.SerializeObject(previewReference) + "," +
                JsonConvert.SerializeObject(url) + "," +
                Math.Max(1, width) + "," + Math.Max(1, height) + "," +
                MetafilePreviewService.RendererVersion + ")");
        }

        public void FailMetafilePreview(string assetId, int width, int height)
        {
            if (!ready || string.IsNullOrWhiteSpace(assetId)) return;
            _ = webView.ExecuteScriptAsync("window.docsetsFailMetafilePreview(" +
                JsonConvert.SerializeObject(assetId) + "," + Math.Max(1, width) + "," +
                Math.Max(1, height) + "," + MetafilePreviewService.RendererVersion + ")");
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.V) || keyData == (Keys.Shift | Keys.Insert))
            {
                if (TryPasteClipboardFiles()) return true;
                if (TryReadClipboardMetafile(out var bytes, out var format, out var width, out var height))
                {
                    MetafileInsertionRequested?.Invoke(bytes, format, width, height);
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private bool TryPasteClipboardFiles()
        {
            if (!ready || FileAttachmentSaveRequested == null) return false;
            try
            {
                if (!Clipboard.ContainsFileDropList()) return false;
                var paths = Clipboard.GetFileDropList().Cast<string>().Where(File.Exists).ToArray();
                if (paths.Length == 0) return false;
                _ = PasteClipboardFilesAsync(paths);
                return true;
            }
            catch (Exception exception)
            {
                DocSetsLog.Current.Error("Вложения", "Не удалось прочитать список файлов из буфера обмена.", exception);
                return false;
            }
        }

        private async Task PasteClipboardFilesAsync(string[] paths)
        {
            var note = linkNodeId;
            var directory = assetDirectory;
            try
            {
                var names = paths.Select(Path.GetFileName).ToArray();
                var result = await webView.ExecuteScriptAsync("window.docsetsReserveClipboardFiles(" +
                    JsonConvert.SerializeObject(names) + ")");
                var requests = JArray.Parse(result);
                for (var index = 0; index < requests.Count && index < paths.Length; index++)
                {
                    if (!IsCurrentAttachmentTarget(note, directory)) return;
                    var request = requests[index];
                    var id = (string)request["id"];
                    var mime = (string)request["mime"];
                    var path = paths[index];
                    try
                    {
                        var bytes = await Task.Run(() =>
                        {
                            EnsureAttachmentSize(new FileInfo(path).Length);
                            return File.ReadAllBytes(path);
                        });
                        if (!IsCurrentAttachmentTarget(note, directory)) return;
                        if (string.IsNullOrEmpty(mime))
                            await SaveFileAttachmentAsync(id, names[index], bytes);
                        else
                            ImageInsertionRequested?.Invoke(Convert.ToBase64String(bytes), mime, names[index], id);
                    }
                    catch (Exception exception)
                    {
                        FailFileAttachment(id, names[index], exception, note, directory, !string.IsNullOrEmpty(mime));
                    }
                }
            }
            catch (Exception exception)
            {
                DocSetsLog.Current.Error("Вложения", "Не удалось вставить файлы из буфера обмена.", exception);
            }
        }

        private bool IsCurrentAttachmentTarget(string note, string directory)
            => !IsDisposed && ready && note == linkNodeId && directory == assetDirectory;

        private static void EnsureAttachmentSize(long size)
        {
            if (size > MaximumAttachmentBytes)
                throw new InvalidDataException("Максимальный размер файла — 32 МиБ.");
        }

        private async Task SaveBrowserFileAttachmentAsync(string id, string name, string data)
        {
            var note = linkNodeId;
            var directory = assetDirectory;
            try
            {
                EnsureAttachmentSize((long)data.Length * 3 / 4 - 2);
                await SaveFileAttachmentAsync(id, name, Convert.FromBase64String(data));
            }
            catch (Exception exception)
            {
                FailFileAttachment(id, name, exception, note, directory);
            }
        }

        private async Task SaveFileAttachmentAsync(string id, string name, byte[] bytes)
        {
            var note = linkNodeId;
            var directory = assetDirectory;
            EnsureAttachmentSize(bytes.Length);
            var save = FileAttachmentSaveRequested;
            if (save == null) throw new InvalidOperationException("Сохранение вложений недоступно.");
            var fileName = Path.GetFileName(name);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = "attachment.bin";
            var reference = await save(bytes, fileName);
            if (!IsCurrentAttachmentTarget(note, directory)) return;
            var html = AttachmentMarkup.Build(reference, fileName);
            await webView.ExecuteScriptAsync("window.docsetsCompleteFileAttachment(" +
                JsonConvert.SerializeObject(id) + "," + JsonConvert.SerializeObject(html) + ")");
        }

        private void FailFileAttachment(string id, string name, Exception exception, string note,
            string directory, bool image = false)
        {
            var message = "Не удалось вставить " + name + ": " + exception.Message;
            DocSetsLog.Current.Error("Вложения", message, exception);
            if (!IsCurrentAttachmentTarget(note, directory)) return;
            if (image)
                FailImage(id, message);
            else
                _ = webView.ExecuteScriptAsync("window.docsetsFailFileAttachment(" +
                    JsonConvert.SerializeObject(id) + "," + JsonConvert.SerializeObject(message) + ")");
        }

        private static bool TryReadClipboardMetafile(out byte[] bytes, out string format,
            out int width, out int height)
        {
            bytes = null; format = null; width = height = 0;
            try
            {
                var value = Clipboard.GetDataObject()?.GetData(DataFormats.EnhancedMetafile) as Metafile;
                if (value != null)
                {
                    using (value)
                    {
                        width = Math.Max(1, value.Width); height = Math.Max(1, value.Height);
                        var handle = value.GetHenhmetafile();
                        try
                        {
                            var size = GetEnhMetaFileBits(handle, 0, null);
                            if (size == 0) return false;
                            bytes = new byte[size];
                            if (GetEnhMetaFileBits(handle, size, bytes) != size) { bytes = null; return false; }
                            format = "emf";
                            return true;
                        }
                        finally { DeleteEnhMetaFile(handle); }
                    }
                }
                return TryReadClipboardWmf(out bytes, out format, out width, out height);
            }
            catch { return false; }
        }

        private static bool TryReadClipboardWmf(out byte[] bytes, out string format,
            out int width, out int height)
        {
            bytes = null; format = null; width = height = 0;
            if (!OpenClipboard(IntPtr.Zero)) return false;
            try
            {
                var memory = GetClipboardData(3); // CF_METAFILEPICT
                if (memory == IntPtr.Zero) return false;
                var pointer = GlobalLock(memory);
                if (pointer == IntPtr.Zero) return false;
                try
                {
                    var pict = (MetaFilePict)System.Runtime.InteropServices.Marshal.PtrToStructure(
                        pointer, typeof(MetaFilePict));
                    var size = GetMetaFileBitsEx(pict.Handle, 0, null);
                    if (size == 0) return false;
                    bytes = new byte[size];
                    if (GetMetaFileBitsEx(pict.Handle, size, bytes) != size) { bytes = null; return false; }
                    width = Math.Max(1, (int)Math.Round(Math.Abs(pict.XExt) * 96d / 2540d));
                    height = Math.Max(1, (int)Math.Round(Math.Abs(pict.YExt) * 96d / 2540d));
                    format = "wmf";
                    return true;
                }
                finally { GlobalUnlock(memory); }
            }
            finally { CloseClipboard(); }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MetaFilePict { public int MappingMode; public int XExt; public int YExt; public IntPtr Handle; }

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern uint GetEnhMetaFileBits(IntPtr hemf, uint bufferSize, byte[] buffer);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern bool DeleteEnhMetaFile(IntPtr hemf);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern uint GetMetaFileBitsEx(IntPtr hmf, uint bufferSize, byte[] buffer);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool OpenClipboard(IntPtr owner);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool CloseClipboard();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetClipboardData(uint format);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern IntPtr GlobalLock(IntPtr memory);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool GlobalUnlock(IntPtr memory);

        public void FailImage(string requestId, string message)
        {
            if (!ready || string.IsNullOrWhiteSpace(requestId)) return;
            _ = webView.ExecuteScriptAsync("window.docsetsFailImage(" +
                JsonConvert.SerializeObject(requestId) + "," + JsonConvert.SerializeObject(message ?? string.Empty) + ")");
        }

        public void InsertResolvedLink(DocumentLink link)
        {
            if (!ready || link == null || string.IsNullOrWhiteSpace(link.Target)) return;
            var href = GetEditorLinkHref(link);
            var payload = new { caption = string.IsNullOrWhiteSpace(link.Caption) ? link.Target : link.Caption, href };
            _ = webView.ExecuteScriptAsync("window.docsetsInsertResolvedLink(" +
                JsonConvert.SerializeObject(payload) + ")");
            FocusEditor();
        }

        public static string GetEditorLinkHref(DocumentLink link)
        {
            var target = link.Target.Trim();
            if (link.Kind == DocumentLinkKind.Bookmark &&
                target.StartsWith(DocumentLink.EmbeddedBookmarkPrefix, StringComparison.Ordinal))
                return "https://docsets.local/bookmark/" + Uri.EscapeDataString(DocumentLink.EmbeddedBookmarkPrefix)
                    + target.Substring(DocumentLink.EmbeddedBookmarkPrefix.Length);

            if (link.Kind == DocumentLinkKind.Symbol && !string.IsNullOrWhiteSpace(link.Project))
                target = link.Project.Trim() + "|" + target;
            if (link.Kind == DocumentLinkKind.Symbol && !string.IsNullOrWhiteSpace(link.SourceId))
                target = link.SourceId.Trim() + "|" + target;
            if (link.Kind == DocumentLinkKind.File && !string.IsNullOrWhiteSpace(link.SourceId))
                target = link.SourceId.Trim() + "|" + target;
            return link.Kind == DocumentLinkKind.Url
                ? target
                : "https://docsets.local/" + link.Kind.ToString().ToLowerInvariant() + "/" + Uri.EscapeDataString(target);
        }

        public void InsertEmbeddedBookmarkLink(DocumentLink link)
        {
            if (!ready || link?.Kind != DocumentLinkKind.Bookmark ||
                string.IsNullOrWhiteSpace(link.Target) ||
                !link.Target.StartsWith(DocumentLink.EmbeddedBookmarkPrefix,
                    StringComparison.Ordinal)) return;

            var bookmark = link.Target.Substring(DocumentLink.EmbeddedBookmarkPrefix.Length);
            var target = DocumentLink.EmbeddedBookmarkPrefix.TrimEnd(':');
            var href = "https://docsets.local/bookmark/" + Uri.EscapeDataString(target);
            var payload = new
            {
                caption = string.IsNullOrWhiteSpace(link.Caption) ? link.Target : link.Caption,
                href,
                bookmark
            };
            _ = webView.ExecuteScriptAsync("window.docsetsInsertEmbeddedBookmarkLink(" +
                JsonConvert.SerializeObject(payload) + ")");
            FocusEditor();
        }

        public void FocusEditor()
        {
            focusWhenReady = true;
            Select();
            Focus();
            if (!ready || webView.CoreWebView2 == null) return;
            webView.Focus();
            _ = webView.ExecuteScriptAsync("window.docsetsFocusEditor && window.docsetsFocusEditor()");
        }

        public void HighlightSearchMatch(string value, int occurrenceIndex)
        {
            if (!ready || string.IsNullOrEmpty(value) || webView.CoreWebView2 == null) return;
            _ = webView.ExecuteScriptAsync(
                "window.docsetsHighlightSearch && window.docsetsHighlightSearch(" +
                JsonConvert.SerializeObject(value) + "," + Math.Max(0, occurrenceIndex) + ")");
            FocusEditor();
        }

        private async void OnHandleCreated(object sender, EventArgs e)
        {
            if (ready || webView.CoreWebView2 != null) return;
            try
            {
                initializationStage = "creating-environment";
                var userDataFolder = string.IsNullOrWhiteSpace(webViewUserDataFolder)
                    ? GetDefaultUserDataFolder()
                    : webViewUserDataFolder;
                Directory.CreateDirectory(userDataFolder);
                DocSetsLog.Current.Info("Jodit", editorName +
                    ": creating WebView2 environment in " + userDataFolder + ".");

                var environmentTask = CoreWebView2Environment.CreateAsync(
                    userDataFolder: userDataFolder);
                var environment = await WaitWithTimeoutAsync(
                    environmentTask, WebViewInitializationTimeout, initializationStage);
                initializationStage = "ensuring-core-webview2";
                await WaitWithTimeoutAsync(
                    webView.EnsureCoreWebView2Async(environment),
                    WebViewInitializationTimeout,
                    initializationStage);
                await WebEditorExternalDropBridge.InstallAsync(webView.CoreWebView2);
                initializationStage = "configuring-webview2";
                webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
                webView.CoreWebView2.Settings.AreDevToolsEnabled = true;
                webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
                webView.CoreWebView2.ContextMenuRequested += OnContextMenuRequested;
                webView.CoreWebView2.NavigationStarting += OnNavigationStarting;
                webView.CoreWebView2.NewWindowRequested += OnNewWindowRequested;
                webView.CoreWebView2.AddWebResourceRequestedFilter(editorHostPrefix + "*", CoreWebView2WebResourceContext.All);
                webView.CoreWebView2.AddWebResourceRequestedFilter(AssetHostPrefix + "*", CoreWebView2WebResourceContext.All);
                webView.CoreWebView2.WebResourceRequested += OnWebResourceRequested;
                webView.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
                initializationStage = "navigating";
                webView.CoreWebView2.Navigate(editorHostPrefix + "index.html");
            }
            catch (Exception exception)
            {
                var failedStage = initializationStage;
                initializationStage = "error at " + failedStage + ": " + exception.Message;
                ShowError("WebView2/" + editorName + " недоступен (" + failedStage + "): " + exception.Message);
            }
        }

        private string GetDefaultUserDataFolder()
        {
            // Desktop, devenv и тесты не должны совместно использовать один Chromium-профиль.
            // Иначе аварийно завершённый Desktop способен заблокировать редактор внутри VS.
            var hostName = AppDomain.CurrentDomain.FriendlyName ?? "DocSets";
            foreach (var invalidCharacter in Path.GetInvalidFileNameChars())
                hostName = hostName.Replace(invalidCharacter, '_');
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DocSets",
                "WebView2",
                hostName,
                defaultProfileName);
        }

        private static async Task<T> WaitWithTimeoutAsync<T>(
            Task<T> task, TimeSpan timeout, string stage)
        {
            var completed = await Task.WhenAny(task, Task.Delay(timeout));
            if (ReferenceEquals(completed, task)) return await task;
            ObserveLateFailure(task);
            throw new TimeoutException(
                "WebView2 initialization timed out at " + stage + ".");
        }

        private static async Task WaitWithTimeoutAsync(
            Task task, TimeSpan timeout, string stage)
        {
            var completed = await Task.WhenAny(task, Task.Delay(timeout));
            if (ReferenceEquals(completed, task))
            {
                await task;
                return;
            }
            ObserveLateFailure(task);
            throw new TimeoutException(
                "WebView2 initialization timed out at " + stage + ".");
        }

        private static void ObserveLateFailure(Task task)
        {
            _ = task.ContinueWith(
                completed => { _ = completed.Exception; },
                TaskContinuationOptions.OnlyOnFaulted);
        }

        private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            initializationStage = e.IsSuccess ? "waiting-for-editor" : "navigation-error: " + e.WebErrorStatus;
            if (!e.IsSuccess) ShowError("Не удалось загрузить " + editorName + ": " + e.WebErrorStatus);
        }

        private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            if (!TryActivateDocSetsLink(e.Uri)) return;
            e.Cancel = true;
        }

        private void OnNewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            if (!TryActivateDocSetsLink(e.Uri)) return;
            e.Handled = true;
        }

        private bool TryActivateDocSetsLink(string uriText)
        {
            if (!Uri.TryCreate(uriText, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Host, "docsets.local", StringComparison.OrdinalIgnoreCase)) return false;

            var parts = uri.AbsolutePath.Trim('/').Split(new[] { '/' }, 2);
            if (parts.Length != 2) return false;
            var kind = parts[0].ToLowerInvariant();
            if (kind != "symbol" && kind != "bookmark" && kind != "file") return false;
            var target = Uri.UnescapeDataString(parts[1]);
            if (kind == "bookmark" && !string.IsNullOrWhiteSpace(uri.Fragment))
                target += "#" + Uri.UnescapeDataString(uri.Fragment.TrimStart('#'));
            LinkActivated?.Invoke(kind + ":" + target);
            return true;
        }

        private async Task SetEditorHtmlAsync(string value)
        {
            if (!ready || webView.CoreWebView2 == null) return;
            loading = true;
            try
            {
                await webView.ExecuteScriptAsync(OutlineScopeScript() + "window.docsetsSetHtml(" +
                    JsonConvert.SerializeObject(value ?? string.Empty) + ")");
            }
            finally { loading = false; }
        }

        private Task SetEditorToolbarVisibleAsync()
        {
            if (!ready || webView.CoreWebView2 == null) return Task.CompletedTask;
            return webView.ExecuteScriptAsync(
                "window.docsetsSetToolbarVisible && window.docsetsSetToolbarVisible(" +
                (toolbarVisible ? "true" : "false") + ")");
        }

        private Task SetEditorNoteTagStylesAsync()
        {
            if (!ready || webView.CoreWebView2 == null) return Task.CompletedTask;
            return webView.ExecuteScriptAsync(
                "window.docsetsSetNoteTagStyles && window.docsetsSetNoteTagStyles(" +
                (string.IsNullOrWhiteSpace(noteTagStylesJson) ? "[]" : noteTagStylesJson) + ")");
        }

        private async Task SetEditorSessionAsync(string value, string session)
        {
            if (!ready || webView.CoreWebView2 == null) return;
            if (string.IsNullOrWhiteSpace(session))
            {
                await SetEditorHtmlAsync(value);
                return;
            }

            loading = true;
            try
            {
                await webView.ExecuteScriptAsync(OutlineScopeScript() + "window.docsetsRestoreSession(" +
                    session + "," + JsonConvert.SerializeObject(value ?? string.Empty) + ")");
            }
            finally { loading = false; }
        }

        private string OutlineScopeScript()
        {
            var scope = string.IsNullOrEmpty(linkNodeId) ? "" : assetDirectory + "|" + linkNodeId;
            return "window.docsetsSetOutlineScope(" + JsonConvert.SerializeObject(scope) + ");";
        }

        private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            JObject message;
            try { message = JObject.Parse(e.WebMessageAsJson); }
            catch { return; }

            switch ((string)message["type"])
            {
                case "ready":
                    var readOnly = (bool?)message["readOnly"] ?? false;
                    var contentEditable = (bool?)message["contentEditable"] ?? false;
                    initializationStage = "ready; readOnly=" + readOnly +
                        "; contentEditable=" + contentEditable;
                    DocSetsLog.Current.Info("Заметки", editorName + ": " + initializationStage);
                    ready = true;
                    if (_noteCodeNavigationEnabled) ApplyNoteCodeNavigation();
                    webView.Visible = true;
                    status.Visible = false;
                    _ = SetEditorSessionAsync(pendingHtml, pendingEditingSession);
                    _ = SetEditorToolbarVisibleAsync();
                    _ = SetEditorNoteTagStylesAsync();
                    if (focusWhenReady) BeginInvoke(new Action(FocusEditor));
                    break;
                case "changed":
                    if (loading) return;
                    cachedHtml = (string)message["html"] ?? cachedHtml ?? string.Empty;
                    SetSaveEnabled(true);
                    CommentChanged?.Invoke(this, EventArgs.Empty);
                    break;
                case "content":
                    if (!loading) cachedHtml = (string)message["html"] ?? string.Empty;
                    break;
                case "editingCompleted":
                    EditingCompleted?.Invoke(this, EventArgs.Empty);
                    break;
                case "save":
                    SaveRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case "link":
                    var linkTarget = (string)message["target"] ?? string.Empty;
                    var embeddedBookmark = (string)message["bookmark"] ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(embeddedBookmark) &&
                        string.Equals(linkTarget, "bookmark:" +
                            DocumentLink.EmbeddedBookmarkPrefix.TrimEnd(':'),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        linkTarget += ":" + embeddedBookmark;
                    }
                    LinkActivated?.Invoke(linkTarget);
                    break;
                case "externalDrop":
                    ExternalSymbolDropRequested?.Invoke((string)message["text"] ?? string.Empty);
                    break;
                case "noteCodeNames":
                    if (message["names"] is JArray names)
                        _ = HighlightNoteCodeAsync((int?)message["request"] ?? 0,
                            names.Where(name => name.Type == JTokenType.String).Take(96)
                                .Select(name => (string)name).ToArray());
                    break;
                case "noteCodeClick":
                    var symbolName = (string)message["name"];
                    if (_noteCodeNavigationEnabled && !string.IsNullOrWhiteSpace(symbolName))
                        NoteCodeNavigationRequested?.Invoke(symbolName);
                    break;
                case "image":
                    var data = (string)message["data"] ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(data))
                        ImageInsertionRequested?.Invoke(data,
                            (string)message["mime"] ?? string.Empty,
                            (string)message["name"] ?? string.Empty,
                            (string)message["requestId"] ?? string.Empty);
                    break;
                case "metafilePreview":
                    MetafilePreviewRequested?.Invoke(
                        (string)message["assetId"] ?? string.Empty,
                        (string)message["originalSrc"] ?? string.Empty,
                        (string)message["format"] ?? string.Empty,
                        Math.Max(1, (int?)message["width"] ?? 1),
                        Math.Max(1, (int?)message["height"] ?? 1));
                    break;
                case "fileAttachment":
                    _ = SaveBrowserFileAttachmentAsync((string)message["requestId"] ?? "",
                        (string)message["name"] ?? "", (string)message["data"] ?? "");
                    break;
                case "fileClipboard":
                    TryPasteClipboardFiles();
                    break;
                case "copyContent":
                    CopyContentToClipboard((string)message["html"], (string)message["text"]);
                    break;
                case "attachment":
                    OpenAttachment((string)message["target"],
                        string.Equals((string)message["action"], "openWith", StringComparison.Ordinal));
                    break;
                case "error":
                    DocSetsLog.Current.Error("Заметки", "Ошибка " + editorName + ": " + ((string)message["message"] ?? string.Empty));
                    break;
            }
        }

        private async void OnContextMenuRequested(object sender, CoreWebView2ContextMenuRequestedEventArgs e)
        {
            if (e.ContextMenuTarget.HasLinkUri)
            {
                var edit = webView.CoreWebView2.Environment.CreateContextMenuItem(
                    "Редактировать ссылку…", null, CoreWebView2ContextMenuItemKind.Command);
                edit.CustomItemSelected += async (_, __) => await EditContextLinkAsync();
                e.MenuItems.Insert(0, edit);
            }

            if (!string.IsNullOrWhiteSpace(linkNodeId))
            {
                var item = webView.CoreWebView2.Environment.CreateContextMenuItem(
                    "Copy Link", null, CoreWebView2ContextMenuItemKind.Command);
                item.CustomItemSelected += async (_, __) => await CreateAnchorAndCopyLinkAsync();
                e.MenuItems.Insert(0, item);
            }

            if (!ready || loading || !e.ContextMenuTarget.IsEditable) return;
            var deferral = e.GetDeferral();
            try
            {
                var json = await webView.ExecuteScriptAsync("window.docsetsGetOutlineContextMenu()");
                var commands = JsonConvert.DeserializeObject<JArray>(json);
                if (commands == null || commands.Count == 0 || IsDisposed) return;
                if (_outlineContextMenu == null)
                {
                    var environment = webView.CoreWebView2.Environment;
                    var menu = environment.CreateContextMenuItem("Секции", null, CoreWebView2ContextMenuItemKind.Submenu);
                    foreach (var command in commands)
                    {
                        var argument = JsonConvert.SerializeObject((string)command["command"]);
                        var child = environment.CreateContextMenuItem((string)command["label"],
                            null, CoreWebView2ContextMenuItemKind.Command);
                        child.CustomItemSelected += async (_, __) => await RunOutlineContextCommandAsync(argument);
                        menu.Children.Add(child);
                    }
                    _outlineContextMenu = menu;
                }

                for (var index = 0; index < commands.Count; index++)
                    _outlineContextMenu.Children[index].IsEnabled = (bool)commands[index]["enabled"];
                e.MenuItems.Insert(0, _outlineContextMenu);
            }
            catch (Exception exception)
            {
                DocSetsLog.Current.Error("Заметки", "Не удалось открыть меню секций.", exception);
            }
            finally { deferral.Complete(); }
        }

        private async Task RunOutlineContextCommandAsync(string argument)
        {
            if (!ready || loading || IsDisposed) return;
            try
            {
                await webView.ExecuteScriptAsync("window.docsetsRunOutlineContextCommand(" + argument + ")");
            }
            catch (Exception exception)
            {
                DocSetsLog.Current.Error("Заметки", "Не удалось выполнить команду секции.", exception);
            }
        }

        private async Task EditContextLinkAsync()
        {
            try
            {
                var result = await webView.ExecuteScriptAsync("window.docsetsReadContextLink()");
                if (result == "null") return;
                var link = JObject.Parse(result);
                var href = (string)link["href"];
                using (var dialog = new NoteLinkDialog(href, (string)link["caption"],
                    (string)link["bookmark"], (string)link["target"], ResolveLinkTargetAsync))
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    var arguments = JsonConvert.SerializeObject(
                        new[] { href, dialog.Href, dialog.Caption, dialog.Bookmark });
                    var updated = await webView.ExecuteScriptAsync(
                        "window.docsetsUpdateContextLink(..." + arguments + ")");
                    if (updated != "true")
                        MessageBox.Show(this, "Ссылка изменилась или заметка закрылась.", "Редактирование ссылки");
                }
            }
            catch (Exception exception)
            {
                DocSetsLog.Current.Error("Links", "Не удалось отредактировать ссылку.", exception);
                MessageBox.Show(this, exception.Message, "Редактирование ссылки");
            }
        }

        private async Task CreateAnchorAndCopyLinkAsync()
        {
            try
            {
                var result = await webView.ExecuteScriptAsync(
                    "window.docsetsCreateAnchor && window.docsetsCreateAnchor()");
                if (string.IsNullOrWhiteSpace(result) || result == "null") return;
                var anchor = JObject.Parse(result);
                var id = (string)anchor["id"];
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(linkNodeId)) return;
                var url = "https://docsets.local/bookmark/" + Uri.EscapeDataString(linkNodeId) +
                    "#" + Uri.EscapeDataString(id);
                var caption = (string)anchor["text"];
                if (string.IsNullOrWhiteSpace(caption)) caption = url;
                var html = "<a href=\"" + System.Net.WebUtility.HtmlEncode(url) + "\">" +
                    System.Net.WebUtility.HtmlEncode(caption) + "</a>";
                var data = new DataObject();
                data.SetData(DataFormats.UnicodeText, url);
                data.SetData(DataFormats.Text, url);
                data.SetData(DataFormats.Html, BuildClipboardHtml(html));
                Clipboard.SetDataObject(data, true);
            }
            catch (Exception exception)
            {
                DocSetsLog.Current.Error("Links", "Failed to create and copy a note anchor.", exception);
            }
        }

        private void OnWebResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri)) return;
            if (string.Equals(uri.Host, editorHost, StringComparison.OrdinalIgnoreCase))
                ServeEditorResource(uri, e);
            else if (string.Equals(uri.Host, "docsets.assets", StringComparison.OrdinalIgnoreCase))
                ServeAsset(uri, e);
        }

        private void ServeEditorResource(Uri uri, CoreWebView2WebResourceRequestedEventArgs e)
        {
            var name = uri.AbsolutePath.Trim('/').ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(name)) name = "index.html";
            string resource;
            string mime;
            if (!TryGetEditorResource(name, out resource, out mime))
            {
                e.Response = CreateResponse(null, 404, "Not Found", "text/plain");
                return;
            }
            var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
            e.Response = stream == null
                ? CreateResponse(null, 404, "Not Found", "text/plain")
                : CreateResponse(stream, 200, "OK", mime);
        }

        protected abstract bool TryGetEditorResource(
            string name, out string resource, out string mime);

        private void ServeAsset(Uri uri, CoreWebView2WebResourceRequestedEventArgs e)
        {
            try
            {
                if (!TryResolveAssetPath(uri, out var fullPath) || !File.Exists(fullPath))
                {
                    e.Response = CreateResponse(null, 404, "Not Found", "text/plain");
                    return;
                }
                e.Response = CreateResponse(File.Open(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite),
                    200, "OK", GetImageMimeType(fullPath));
            }
            catch
            {
                e.Response = CreateResponse(null, 500, "Error", "text/plain");
            }
        }

        private bool TryResolveAssetPath(Uri uri, out string fullPath)
        {
            fullPath = string.Empty;
            if (uri == null || string.IsNullOrWhiteSpace(assetDirectory)) return false;
            var relative = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'))
                .Replace('/', Path.DirectorySeparatorChar);
            var root = Path.GetFullPath(assetDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            fullPath = Path.GetFullPath(Path.Combine(root, relative));
            return fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        private CoreWebView2WebResourceResponse CreateResponse(Stream stream, int statusCode, string reason, string mime)
        {
            return webView.CoreWebView2.Environment.CreateWebResourceResponse(
                stream ?? new MemoryStream(), statusCode, reason, "Content-Type: " + mime + "\r\nCache-Control: no-cache");
        }

        private void CopyContentToClipboard(string html, string plainText)
        {
            try
            {
                var fragment = Regex.Replace(html ?? string.Empty,
                    "(?<prefix>\\bsrc\\s*=\\s*['\"])(?<url>https://docsets\\.assets/[^'\"]+)(?<suffix>['\"])",
                    match =>
                    {
                        if (!Uri.TryCreate(match.Groups["url"].Value, UriKind.Absolute, out var uri) ||
                            !TryResolveAssetPath(uri, out var path)) return match.Value;
                        return match.Groups["prefix"].Value + new Uri(path).AbsoluteUri + match.Groups["suffix"].Value;
                    }, RegexOptions.IgnoreCase);
                var data = new DataObject();
                data.SetData(DataFormats.UnicodeText, plainText ?? string.Empty);
                data.SetData(DataFormats.Text, plainText ?? string.Empty);
                data.SetData(DataFormats.Html, BuildClipboardHtml(fragment));
                var originalMatch = Regex.Match(html ?? string.Empty,
                    "data-docsets-original-src\\s*=\\s*['\"](?<src>asset:[^'\"]+)['\"]",
                    RegexOptions.IgnoreCase);
                var formatMatch = Regex.Match(html ?? string.Empty,
                    "data-docsets-original-format\\s*=\\s*['\"](?<format>emf|wmf)['\"]",
                    RegexOptions.IgnoreCase);
                var previewMatch = Regex.Match(fragment,
                    "<img[^>]+src\\s*=\\s*['\"](?<src>file:[^'\"]+)['\"]",
                    RegexOptions.IgnoreCase);
                Metafile original = null;
                Bitmap preview = null;
                if (originalMatch.Success && TryResolveStoredAsset(originalMatch.Groups["src"].Value,
                        out var originalPath) && File.Exists(originalPath))
                {
                    original = new Metafile(originalPath);
                    data.SetData(string.Equals(formatMatch.Groups["format"].Value, "wmf",
                        StringComparison.OrdinalIgnoreCase) ? DataFormats.MetafilePict :
                        DataFormats.EnhancedMetafile, original);
                }
                if (previewMatch.Success && Uri.TryCreate(previewMatch.Groups["src"].Value,
                        UriKind.Absolute, out var previewUri) && File.Exists(previewUri.LocalPath))
                {
                    using (var loaded = Image.FromFile(previewUri.LocalPath)) preview = new Bitmap(loaded);
                    data.SetData(DataFormats.Bitmap, preview);
                }
                Clipboard.SetDataObject(data, true);
                original?.Dispose();
                preview?.Dispose();
            }
            catch (Exception exception)
            {
                DocSetsLog.Current.Error("Изображения", "Не удалось скопировать HTML-заметку.", exception);
            }
        }

        private bool TryResolveStoredAsset(string reference, out string path)
        {
            path = null;
            if (string.IsNullOrWhiteSpace(assetDirectory) ||
                !reference.StartsWith("asset:", StringComparison.OrdinalIgnoreCase)) return false;
            var relative = reference.Substring(6).Replace('/', Path.DirectorySeparatorChar)
                .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var root = Path.GetFullPath(assetDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var candidate = Path.GetFullPath(Path.Combine(assetDirectory, relative));
            if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
            path = candidate;
            return true;
        }

        private void OpenAttachment(string target, bool openWith)
        {
            try
            {
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) ||
                    !string.Equals(uri.Host, "docsets.assets", StringComparison.OrdinalIgnoreCase) ||
                    !TryResolveAssetPath(uri, out var path))
                    throw new InvalidDataException("Некорректный путь вложения.");
                if (!File.Exists(path))
                    throw new FileNotFoundException("Вложенный файл не найден.", path);
                if (openWith)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "rundll32.exe",
                        Arguments = "shell32.dll,OpenAs_RunDLL \"" + path.Replace("\"", "") + "\"",
                        UseShellExecute = true
                    });
                }
                else
                {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                }
            }
            catch (Exception exception)
            {
                DocSetsLog.Current.Error("Attachments", "Не удалось открыть вложенный файл.", exception);
                MessageBox.Show(this,
                    "Не удалось открыть вложенный файл.\r\n\r\n" + exception.Message,
                    "Вложение DocSets", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        public static string BuildClipboardHtml(string fragment)
        {
            const string headerTemplate =
                "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\n" +
                "StartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
            const string fragmentStart = "<!--StartFragment-->";
            const string fragmentEnd = "<!--EndFragment-->";
            var body = "<html><body>" + fragmentStart + (fragment ?? string.Empty) +
                fragmentEnd + "</body></html>";
            var emptyHeader = string.Format(headerTemplate, 0, 0, 0, 0);
            var startHtml = Encoding.UTF8.GetByteCount(emptyHeader);
            var startFragment = startHtml + Encoding.UTF8.GetByteCount("<html><body>" + fragmentStart);
            var endFragment = startFragment + Encoding.UTF8.GetByteCount(fragment ?? string.Empty);
            var endHtml = startHtml + Encoding.UTF8.GetByteCount(body);
            return string.Format(headerTemplate, startHtml, endHtml, startFragment, endFragment) + body;
        }

        private static string GetImageMimeType(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".png": return "image/png";
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".gif": return "image/gif";
                case ".webp": return "image/webp";
                default: return "application/octet-stream";
            }
        }

        private void ShowError(string message)
        {
            status.Text = message;
            status.Visible = true;
            webView.Visible = false;
            DocSetsLog.Current.Error("Заметки", message);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                HandleCreated -= OnHandleCreated;
                if (webView.CoreWebView2 != null)
                {
                    webView.CoreWebView2.WebMessageReceived -= OnWebMessageReceived;
                    webView.CoreWebView2.ContextMenuRequested -= OnContextMenuRequested;
                    webView.CoreWebView2.NavigationStarting -= OnNavigationStarting;
                    webView.CoreWebView2.NewWindowRequested -= OnNewWindowRequested;
                    webView.CoreWebView2.WebResourceRequested -= OnWebResourceRequested;
                    webView.CoreWebView2.NavigationCompleted -= OnNavigationCompleted;
                }
                webView.Dispose();
                status.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
