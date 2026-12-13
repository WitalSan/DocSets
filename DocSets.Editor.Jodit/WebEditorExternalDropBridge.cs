using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json;
using System.Threading.Tasks;

namespace DocSets
{
    /// <summary>
    /// Единый браузерный конвейер перетаскивания текста для редакторов заметок.
    /// Редактор отвечает только за представление уже разрешённой ссылки.
    /// </summary>
    public static class WebEditorExternalDropBridge
    {
        private const string Script = @"
(() => {
  if (window.docsetsExternalDropBridgeInstalled) return;
  window.docsetsExternalDropBridgeInstalled = true;
  let internalDrag = false;
  let dropCaret = null;
  const send = text => window.chrome.webview.postMessage({ type: 'externalDrop', text: String(text || '') });
  const isText = transfer => transfer && (!transfer.files || transfer.files.length === 0) &&
    !Array.from(transfer.types || []).includes('Files') &&
    (!transfer.types || Array.from(transfer.types).some(x => x === 'text/plain' || x === 'Text' || x === 'text'));
  const editorAt = target => target?.closest?.('[contenteditable=true]');
  const rangeAt = (event, editable) => {
    if (event.clientX < 0 || event.clientY < 0) return null;
    const range = document.caretRangeFromPoint(event.clientX, event.clientY);
    return range && editable.contains(range.startContainer) ? range : null;
  };
  const hideDropCaret = () => {
    dropCaret?.remove();
    dropCaret = null;
  };
  const caretBounds = range => {
    const rect = range.getBoundingClientRect();
    if (rect.height) return rect;
    const container = range.startContainer;
    const block = container.nodeType === Node.ELEMENT_NODE ? container : container.parentElement;
    const next = container.childNodes[range.startOffset];
    const previous = container.childNodes[range.startOffset - 1];
    const edge = next || previous;
    if (edge) {
      const neighbor = document.createRange();
      neighbor.selectNodeContents(edge);
      neighbor.collapse(!!next);
      const box = neighbor.getBoundingClientRect();
      if (box.height) return box;
      const lineBreak = edge.nodeName === 'BR' ? edge.getBoundingClientRect() : null;
      if (lineBreak?.height) return lineBreak;
    }
    const box = block.getBoundingClientRect();
    const style = getComputedStyle(block);
    const left = style.direction === 'rtl'
      ? box.right - parseFloat(style.paddingRight) - parseFloat(style.borderRightWidth)
      : box.left + parseFloat(style.paddingLeft) + parseFloat(style.borderLeftWidth);
    return {
      left, top: box.top + parseFloat(style.paddingTop) + parseFloat(style.borderTopWidth),
      height: parseFloat(style.lineHeight) || parseFloat(style.fontSize) * 1.2
    };
  };
  const showDropCaret = range => {
    if (!range) return hideDropCaret();
    const { left, top, height } = caretBounds(range);
    if (!dropCaret) {
      dropCaret = document.createElement('div');
      dropCaret.className = 'docsets-drop-caret';
      dropCaret.setAttribute('aria-hidden', 'true');
      Object.assign(dropCaret.style, {
        position: 'fixed', pointerEvents: 'none', zIndex: '2147483647',
        width: '2px', backgroundColor: 'Highlight', boxShadow: '0 0 0 1px Canvas'
      });
      document.body.appendChild(dropCaret);
    }
    Object.assign(dropCaret.style, { left: left + 'px', top: top + 'px', height: height + 'px' });
  };
  document.addEventListener('dragstart', event => { internalDrag = !!editorAt(event.target); }, true);
  document.addEventListener('dragend', () => {
    internalDrag = false;
    hideDropCaret();
  }, true);
  document.addEventListener('dragleave', event => {
    if (!editorAt(event.target) || editorAt(event.target) !== editorAt(event.relatedTarget)) hideDropCaret();
  }, true);
  window.addEventListener('blur', hideDropCaret);
  document.addEventListener('dragover', event => {
    const editable = editorAt(event.target);
    if (internalDrag || !editable || !isText(event.dataTransfer)) return hideDropCaret();
    event.preventDefault();
    event.stopImmediatePropagation();
    event.dataTransfer.dropEffect = 'copy';
    window.docsetsLastExternalDropEffect = 'copy';
    showDropCaret(rangeAt(event, editable));
  }, true);
  document.addEventListener('drop', event => {
    hideDropCaret();
    const editable = editorAt(event.target);
    if (internalDrag || !editable || !isText(event.dataTransfer)) return;
    const text = event.dataTransfer.getData('text/plain') ||
      event.dataTransfer.getData('Text') || event.dataTransfer.getData('text') || '';
    if (!text.trim()) return;
    event.preventDefault();
    event.stopImmediatePropagation();
    event.dataTransfer.dropEffect = 'copy';
    window.docsetsLastExternalDropEffect = 'copy';
    const range = rangeAt(event, editable);
    if (range) {
      editable.focus({ preventScroll: true });
      const selection = window.getSelection();
      selection.removeAllRanges();
      selection.addRange(range);
    }
    send(text);
  }, true);
  window.docsetsTestExternalTextDrop = text => {
    const target = document.querySelector('.jodit-wysiwyg,[contenteditable=true]');
    if (!target) return { accepted: false, reason: 'editor-not-found' };
    const transfer = new DataTransfer();
    transfer.setData('text/plain', String(text || ''));
    const insertion = getSelection().getRangeAt(0).cloneRange();
    const first = insertion.cloneRange();
    first.setStart(first.startContainer, 0);
    first.collapse(true);
    const dispatch = (name, range, relatedTarget = null) => {
      const { left, top, height } = range.getBoundingClientRect();
      return !target.dispatchEvent(new DragEvent(name, {
        bubbles: true, cancelable: true, dataTransfer: transfer, relatedTarget,
        clientX: Math.round(left), clientY: Math.round(top + height / 2)
      }));
    };
    target.blur();
    const initialAccepted = dispatch('dragover', first);
    const firstPosition = dropCaret?.style.left;
    dispatch('dragleave', first, document.body);
    const clearedOnLeave = !dropCaret;
    const overAccepted = dispatch('dragover', insertion);
    const previewMoved = !!firstPosition && !!dropCaret && dropCaret.style.left !== firstPosition;
    const dropAccepted = dispatch('drop', insertion);
    return {
      accepted: initialAccepted && overAccepted && dropAccepted,
      dropEffect: window.docsetsLastExternalDropEffect || transfer.dropEffect,
      previewMoved, previewCleared: clearedOnLeave && !dropCaret
    };
  };
})();";

        public static Task InstallAsync(CoreWebView2 webView)
            => webView.AddScriptToExecuteOnDocumentCreatedAsync(Script);

        public static async Task<ExternalDropTestResult> SimulateAsync(
            CoreWebView2 webView, string text)
        {
            var json = await webView.ExecuteScriptAsync(
                "window.docsetsTestExternalTextDrop(" + JsonConvert.SerializeObject(text ?? string.Empty) + ")");
            return JsonConvert.DeserializeObject<ExternalDropTestResult>(json);
        }
    }

    public sealed class ExternalDropTestResult
    {
        public bool Accepted { get; set; }
        public string DropEffect { get; set; }
        public string Reason { get; set; }
        public bool PreviewMoved { get; set; }
        public bool PreviewCleared { get; set; }
    }
}
