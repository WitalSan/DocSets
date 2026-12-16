(() => {
  'use strict';

  const ASSET_PREFIX = 'https://docsets.assets/';
  const LINK_PREFIX = 'https://docsets.local/';
  let editor = null;
  let suppressChanges = false;
  let contentTimer = 0;
  let requestNumber = 0;
  let pasteOptions = null;
  let lastPastedPlainText = null;
  let syntaxHighlightTimer = 0;
  let syntaxHighlightFrame = 0;
  const syntaxHighlightNames = new Set();
  let noteTagStyles = [];
  let noteTagButton = null;
  let noteTagMenu = null;
  let noteTagSavedRange = null;
  let metafileCheckTimer = 0;
  const pendingMetafilePreviews = new Set();
  const METAFILE_RENDERER_VERSION = 1;
  const METAFILE_DENSITY = 2;

  const send = value => {
    if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage(value);
  };

  function noteTagGlyph(tag) {
    const icon = (tag && tag.getAttribute('data-docsets-tag-icon') || 'tag').toLowerCase();
    const completed = (tag && tag.getAttribute('data-docsets-tag-state') || '').toLowerCase() === 'completed';
    const glyphs = {
      checkbox: completed ? '☑' : '☐', important: '★', question: '?', tag: '◆',
      definition: '≡', highlight: '✎', contact: '●', 'client-request': '●',
      address: '⌂', phone: '☎', callback: '☎', website: '◎', idea: '☀',
      password: '⚿', critical: '⚠', 'project-a': 'A', 'project-b': 'B',
      remember: '●', movie: '▶', book: '▤', music: '♪', article: '▧',
      blog: '✎', discuss: '◉', email: '✉', meeting: '▦',
      'priority-1': '1', 'priority-2': '2'
    };
    return glyphs[icon] || '◆';
  }

  function refreshNoteTagIcon(tag) {
    if (!tag) return;
    const icon = Array.from(tag.children || []).find(child =>
      child.classList && child.classList.contains('docsets-note-tag-icon'));
    if (icon) icon.textContent = noteTagGlyph(tag);
  }

  const noteTagBlockSelector = 'p,div,li,h1,h2,h3,h4,h5,h6,td,th';

  function closestNoteTagBlock(node) {
    const element = node && node.nodeType === Node.ELEMENT_NODE ? node : node && node.parentElement;
    const block = element && element.closest ? element.closest(noteTagBlockSelector) : null;
    return block && editor && editor.editor.contains(block) ? block : null;
  }

  function selectedNoteTagBlocks(range) {
    if (!editor || !range) return [];
    if (range.collapsed) {
      const block = closestNoteTagBlock(range.startContainer);
      return block ? [block] : [];
    }
    const blocks = [];
    const seen = new Set();
    const walker = document.createTreeWalker(editor.editor, NodeFilter.SHOW_TEXT);
    let node;
    while ((node = walker.nextNode())) {
      let intersects = false;
      try { intersects = range.intersectsNode(node); } catch (_) { }
      if (!intersects) continue;
      const block = closestNoteTagBlock(node);
      if (block && !seen.has(block)) {
        seen.add(block);
        blocks.push(block);
      }
    }
    if (!blocks.length) {
      [range.startContainer, range.endContainer].forEach(node => {
        const block = closestNoteTagBlock(node);
        if (block && !seen.has(block)) { seen.add(block); blocks.push(block); }
      });
    }
    return blocks;
  }

  function currentNoteTagBlock(range) {
    return range ? closestNoteTagBlock(range.startContainer) : null;
  }

  function editorRange() {
    if (!editor) return null;
    const selection = window.getSelection();
    if (!selection || !selection.rangeCount) return null;
    const range = selection.getRangeAt(0);
    const start = range.startContainer.nodeType === Node.ELEMENT_NODE
      ? range.startContainer : range.startContainer.parentElement;
    return start && (start === editor.editor || editor.editor.contains(start))
      ? range.cloneRange() : null;
  }

  function rememberNoteTagRange() {
    const range = editorRange();
    if (range) noteTagSavedRange = range;
    return range;
  }

  function blockHasNoteTag(block, styleId) {
    return Array.from(block.querySelectorAll('.docsets-note-tag')).some(tag =>
      (tag.getAttribute('data-docsets-tag-style-id') || '') === styleId);
  }

  function unwrapNoteTag(tag) {
    const content = Array.from(tag.children || []).find(child =>
      child.classList && child.classList.contains('docsets-note-tag-content'));
    const source = content || tag;
    const fragment = document.createDocumentFragment();
    while (source.firstChild) fragment.appendChild(source.firstChild);
    tag.replaceWith(fragment);
  }

  function createNoteTagElement(style, block) {
    const tag = document.createElement('span');
    tag.className = 'docsets-note-tag';
    tag.setAttribute('data-docsets-note-tag-id',
      window.crypto && crypto.randomUUID ? crypto.randomUUID().replace(/-/g, '') :
        Date.now().toString(16) + Math.random().toString(16).slice(2));
    tag.setAttribute('data-docsets-tag-style-id', style.id);
    tag.setAttribute('data-docsets-tag-state', 'active');
    tag.setAttribute('data-docsets-tag-behavior', String(style.behavior || 'Marker').toLowerCase());
    tag.setAttribute('data-docsets-tag-icon', style.icon || 'tag');
    tag.setAttribute('data-docsets-tag-name', style.name || style.id);
    tag.setAttribute('data-docsets-note-tag-source', 'docsets');
    if (/^(#[0-9a-f]{3,8}|[a-z]+)$/i.test(style.color || ''))
      tag.style.setProperty('--docsets-note-tag-color', style.color);

    const icon = document.createElement('span');
    icon.className = 'docsets-note-tag-icon';
    icon.contentEditable = 'false';
    icon.title = style.name || style.id;
    icon.textContent = noteTagGlyph(tag);
    const content = document.createElement('span');
    content.className = 'docsets-note-tag-content';
    while (block.firstChild) content.appendChild(block.firstChild);
    tag.appendChild(icon);
    tag.appendChild(content);
    block.appendChild(tag);
  }

  function setNoteTagForRange(styleId, range) {
    const style = noteTagStyles.find(item => item.id === styleId);
    const block = currentNoteTagBlock(range);
    if (!style || !block) return false;
    if (blockHasNoteTag(block, styleId)) {
      Array.from(block.querySelectorAll('.docsets-note-tag')).filter(tag =>
        (tag.getAttribute('data-docsets-tag-style-id') || '') === styleId)
        .reverse().forEach(unwrapNoteTag);
    } else {
      createNoteTagElement(style, block);
    }
    editor.synchronizeValues();
    editor.events.fire('change', editor.value);
    return true;
  }

  function removeNoteTagAtCaret(range) {
    if (!range || !range.collapsed) return false;
    let tag = null;
    const container = range.startContainer;
    if (container.nodeType === Node.ELEMENT_NODE) {
      const next = container.childNodes[range.startOffset];
      tag = next && next.nodeType === Node.ELEMENT_NODE && next.classList.contains('docsets-note-tag')
        ? next : null;
    }
    if (!tag) {
      const element = container.nodeType === Node.ELEMENT_NODE ? container : container.parentElement;
      const content = element && element.closest ? element.closest('.docsets-note-tag-content') : null;
      if (content) {
        const before = document.createRange();
        before.selectNodeContents(content);
        before.setEnd(range.startContainer, range.startOffset);
        if (!(before.toString() || '').length) tag = content.closest('.docsets-note-tag');
      }
    }
    if (!tag) return false;
    // Маркер проходит через unwrap вместе с содержимым и позволяет восстановить
    // каретку в той же логической позиции, в том числе при нескольких вложенных тегах.
    const marker = document.createElement('span');
    marker.setAttribute('data-docsets-note-tag-caret', '');
    marker.style.display = 'none';
    const markerRange = range.cloneRange();
    markerRange.collapse(true);
    markerRange.insertNode(marker);
    unwrapNoteTag(tag);
    const caretParent = marker.parentNode;
    const caretOffset = caretParent ? Array.prototype.indexOf.call(caretParent.childNodes, marker) : 0;
    if (caretParent) marker.remove();
    editor.synchronizeValues();
    editor.events.fire('change', editor.value);
    if (caretParent) {
      const caret = document.createRange();
      caret.setStart(caretParent, Math.min(caretOffset, caretParent.childNodes.length));
      caret.collapse(true);
      const selection = window.getSelection();
      selection.removeAllRanges();
      selection.addRange(caret);
      noteTagSavedRange = caret.cloneRange();
    }
    return true;
  }

  function closeNoteTagMenu() {
    if (noteTagMenu) noteTagMenu.remove();
    noteTagMenu = null;
  }

  function showNoteTagMenu() {
    closeNoteTagMenu();
    if (!noteTagButton || !noteTagStyles.length) return;
    const range = noteTagSavedRange;
    const block = currentNoteTagBlock(range);
    const menu = document.createElement('div');
    menu.className = 'docsets-note-tags-menu';
    menu.setAttribute('role', 'menu');
    noteTagStyles.forEach((style, index) => {
      const label = document.createElement('label');
      const checkbox = document.createElement('input');
      checkbox.type = 'checkbox';
      checkbox.checked = !!block && blockHasNoteTag(block, style.id);
      const icon = document.createElement('span');
      icon.className = 'docsets-note-tags-menu-icon';
      icon.textContent = noteTagGlyph({ getAttribute: name => name === 'data-docsets-tag-icon'
        ? (style.icon || 'tag') : 'active' });
      const caption = document.createElement('span');
      caption.textContent = (style.name || style.id) + (index < 9 ? ' (CTRL+' + (index + 1) + ')' : '');
      label.appendChild(checkbox);
      label.appendChild(icon);
      label.appendChild(caption);
      label.addEventListener('mousedown', event => event.preventDefault());
      label.addEventListener('click', event => {
        event.preventDefault();
        event.stopPropagation();
        setNoteTagForRange(style.id, range);
        noteTagSavedRange = range;
        showNoteTagMenu();
      });
      menu.appendChild(label);
    });
    document.body.appendChild(menu);
    noteTagMenu = menu;
    const rect = noteTagButton.getBoundingClientRect();
    menu.style.left = Math.max(4, Math.min(rect.left,
      window.innerWidth - menu.offsetWidth - 4)) + 'px';
    menu.style.top = Math.max(4, Math.min(rect.bottom + 3,
      window.innerHeight - menu.offsetHeight - 4)) + 'px';
  }

  function transformHtml(value, toEditor) {
    const template = document.createElement('template');
    template.innerHTML = value || '';
    template.content.querySelectorAll('.docsets-note-tag').forEach(tag => {
      let icon = Array.from(tag.children || []).find(child =>
        child.classList && child.classList.contains('docsets-note-tag-icon'));
      // Repair notes saved by older builds after Jodit removed the empty icon host.
      if (toEditor && !icon) {
        icon = document.createElement('span');
        icon.className = 'docsets-note-tag-icon';
        icon.setAttribute('contenteditable', 'false');
        icon.setAttribute('title', tag.getAttribute('data-docsets-tag-name') || '');
        tag.insertBefore(icon, tag.firstChild);
      }
      if (icon && (!(icon.textContent || '').trim() || icon.textContent === '\uFEFF'))
        icon.textContent = noteTagGlyph(tag);
    });
    template.content.querySelectorAll('img[src]').forEach(image => {
      const source = image.getAttribute('src') || '';
      if (toEditor && source.toLowerCase().startsWith('asset:'))
        image.setAttribute('src', ASSET_PREFIX + source.substring(6).replace(/^\/+/, ''));
      else if (!toEditor && source.toLowerCase().startsWith(ASSET_PREFIX))
        image.setAttribute('src', 'asset:' + source.substring(ASSET_PREFIX.length));
    });
    template.content.querySelectorAll('[data-docsets-attachment]').forEach(attachment => {
      const source = attachment.getAttribute('data-docsets-attachment') || '';
      if (toEditor && source.toLowerCase().startsWith('asset:'))
        attachment.setAttribute('data-docsets-attachment',
          ASSET_PREFIX + source.substring(6).replace(/^\/+/, '').split('/').map(encodeURIComponent).join('/'));
      else if (!toEditor && source.toLowerCase().startsWith(ASSET_PREFIX)) {
        const path = source.substring(ASSET_PREFIX.length);
        let decoded = path;
        try { decoded = decodeURIComponent(path); } catch (_) { }
        attachment.setAttribute('data-docsets-attachment', 'asset:' + decoded);
      }
    });
    if (!toEditor)
      template.content.querySelectorAll('[data-docsets-file-request]').forEach(marker => marker.remove());
    template.content.querySelectorAll('a[href]').forEach(anchor => {
      const href = anchor.getAttribute('href') || '';
      if (toEditor) {
        const match = /^(symbol|bookmark|file):(.*)$/i.exec(href);
        if (match)
          anchor.setAttribute('href', LINK_PREFIX + match[1].toLowerCase() + '/' + encodeURIComponent(match[2]));
      } else {
        try {
          const uri = new URL(href);
          if (uri.hostname.toLowerCase() !== 'docsets.local') return;
          const parts = uri.pathname.replace(/^\/+/, '').split('/');
          if (parts.length >= 2 && /^(symbol|bookmark|file)$/i.test(parts[0]))
            anchor.setAttribute('href', parts[0].toLowerCase() + ':' +
              decodeURIComponent(parts.slice(1).join('/')) +
              (uri.hash ? decodeURIComponent(uri.hash) : ''));
        } catch (_) { }
      }
    });
    return template.innerHTML;
  }

  const toEditorHtml = value => transformHtml(value, true);
  const fromEditorHtml = value => transformHtml(value, false);
  const currentHtml = () => editor ? fromEditorHtml(editor.value || '') : '';

  const outlineSelector = 'details[data-docsets-section]';
  const outlineBody = 'div[data-docsets-section-body]';
  const outlineTitleTags = /^(P|DIV|H[1-6])$/;
  const outlineCommands = {
    KeyH: { command: 'create', label: 'Создать секцию' },
    KeyU: { command: 'unwrap', label: 'Удалить секцию' },
    KeyM: { command: 'toggle', label: 'Свернуть или раскрыть секцию' },
    KeyA: { command: 'collapse', label: 'Свернуть всё' },
    KeyX: { command: 'expand', label: 'Развернуть всё' },
    KeyL: { command: 'toggleAll', label: 'Переключить сворачивание всех секций' }
  };
  const outlineMenuLabels = Object.fromEntries(Object.entries(outlineCommands).map(([key, { command, label }]) =>
    [command, label + ' (Ctrl+M, Ctrl+' + key.slice(3) + ')']));
  const outlineStyle = document.createElement('style');
  document.head.appendChild(outlineStyle);
  let outlineScope = '';
  let foldedSections = new Set();
  let outlineChordUntil = 0;
  let contextOutlineRange = null;

  function drawOutlineState() {
    outlineStyle.textContent = Array.from(foldedSections, id => {
      const section = 'details[data-docsets-section=' + CSS.escape(id) + ']';
      return section + ' > [data-docsets-section-body] { display: none; }\n' +
        section + ' > summary { --docsets-outline-icon: "+"; }';
    }).join('\n');
  }

  window.docsetsSetOutlineScope = scope => {
    const key = scope ? 'docsets-outline:' + scope : '';
    if (key === outlineScope) return;
    outlineScope = key;
    foldedSections = new Set();
    try {
      const saved = key ? JSON.parse(localStorage.getItem(key) || '[]') : [];
      if (Array.isArray(saved))
        foldedSections = new Set(saved.filter(id => typeof id === 'string' && id));
    } catch (_) { }
    drawOutlineState();
  };

  function updateOutlineState() {
    drawOutlineState();
    try {
      if (outlineScope)
        localStorage.setItem(outlineScope, JSON.stringify(Array.from(foldedSections)));
    } catch (_) { }
  }

  window.docsetsRevealOutline = target => {
    let updated = false;
    for (let node = target; node && node !== editor?.editor; node = node.parentElement) {
      if (node.matches(outlineSelector) && foldedSections.delete(node.dataset.docsetsSection))
        updated = true;
    }
    if (updated) updateOutlineState();
    return updated;
  };

  function outlineSelection() {
    const root = editor.editor;
    const selection = window.getSelection();
    const range = selection?.rangeCount ? selection.getRangeAt(0) : null;
    if (range && root.contains(range.commonAncestorContainer)) return range.cloneRange();
    if (noteTagSavedRange && root.contains(noteTagSavedRange.commonAncestorContainer))
      return noteTagSavedRange.cloneRange();
    return null;
  }

  function outlineElement(node) {
    return node?.nodeType === Node.ELEMENT_NODE ? node : node?.parentElement;
  }

  function outlineChildren(range) {
    if (!range || range.collapsed) return [];
    const root = editor.editor;
    const ancestor = outlineElement(range.commonAncestorContainer);
    const body = ancestor.closest(outlineBody);
    const scope = body && root.contains(body) ? body : root;
    let container = scope;
    for (let block = ancestor.closest('div'); block && block !== scope; block = block.parentElement.closest('div')) {
      if (Array.from(block.children).some(child => lineBlock.test(child.nodeName))) {
        container = block;
        break;
      }
    }
    const children = Array.from(container.childNodes).filter(node => range.intersectsNode(node));
    const last = children[children.length - 1];
    if (last?.nodeType === Node.ELEMENT_NODE && last.contains(range.endContainer)) {
      const line = document.createRange();
      line.selectNodeContents(last);
      if (sameLineStart(line, range.endContainer, range.endOffset)) children.pop();
    }
    return children.filter(node => node.nodeType !== Node.TEXT_NODE || node.data.trim());
  }

  function editOutline(range, change) {
    if (range) restoreRange(range);
    const history = editor.history;
    const before = history.snapshot.make();
    if (history.startValue.html !== before.html) history.updateStack();
    else history.startValue = before;
    editor.s.save();
    try { change(); }
    finally { editor.s.restore(); }
    editor.synchronizeValues();
    history.updateStack();
    return true;
  }

  function selectedOutlineLines(block, selection) {
    if (!outlineTitleTags.test(block?.nodeName) ||
        Array.from(block.children).some(child => lineBlock.test(child.nodeName))) return [];
    return collectIndentLines(block).filter(({ range }) => {
      const start = range.comparePoint(selection.startContainer, selection.startOffset);
      if (start > 0 || range.comparePoint(selection.endContainer, selection.endOffset) < 0 ||
          sameLineStart(range, selection.endContainer, selection.endOffset)) return false;
      if (start < 0 || range.collapsed) return true;
      const suffix = range.cloneRange();
      suffix.setStart(selection.startContainer, selection.startOffset);
      return hasLineContent(suffix);
    });
  }

  function splitOutlineBlock(block, lineBreak) {
    const tailRange = document.createRange();
    tailRange.selectNodeContents(block);
    tailRange.setStartAfter(lineBreak);
    const tail = block.cloneNode(false);
    tail.removeAttribute('id');
    tail.append(tailRange.extractContents());
    lineBreak.remove();
    block.after(tail);
    return tail;
  }

  function newOutlineSection() {
    const section = document.createElement('details');
    section.open = true;
    section.dataset.docsetsSection = 'section-' + (
      self.crypto?.randomUUID ? crypto.randomUUID() :
        Date.now().toString(36) + '-' + Math.random().toString(36).slice(2));
    const summary = document.createElement('summary');
    const body = document.createElement('div');
    body.dataset.docsetsSectionBody = '';
    section.append(summary, body);
    return { section, summary, body };
  }

  function outlineObjectTitle(block) {
    if (block.localName === 'pre') return 'Блок кода';
    const titles = new Set(Array.from(editor.editor.querySelectorAll(
      'details[data-docsets-section-object="table"] > summary'), summary => summary.textContent.trim()));
    let number = 1;
    while (titles.has('Таблица-' + number)) number++;
    return 'Таблица-' + number;
  }

  function outlineObject(range) {
    const block = outlineElement(range?.startContainer)?.closest('table, pre');
    if (!block?.contains(range.endContainer)) return null;
    const parent = block.parentElement;
    if (parent.matches(outlineBody) && parent.children.length === 1 &&
        parent.parentElement.dataset.docsetsSectionObject === block.localName) return null;
    return block;
  }

  function createObjectOutline(range, block) {
    const title = outlineObjectTitle(block);
    return editOutline(range, () => {
      const { section, summary, body } = newOutlineSection();
      section.dataset.docsetsSectionObject = block.localName;
      section.dataset.docsetsSectionDefaultTitle = title;
      summary.textContent = title;
      block.replaceWith(section);
      body.appendChild(block);
    });
  }

  function outlineTextPlan(range) {
    const children = outlineChildren(range);
    const first = children[0];
    const last = children[children.length - 1];
    const firstLines = selectedOutlineLines(first, range);
    if (!firstLines.length || (first === last && firstLines.length < 2)) return null;
    const lastLines = first === last ? firstLines : selectedOutlineLines(last, range);
    const { previousBreak, nextBreak: titleBreak } = firstLines[0];
    return { first, last, previousBreak, titleBreak, suffixBreak: lastLines[lastLines.length - 1]?.nextBreak };
  }

  function createOutline(range) {
    const block = outlineObject(range);
    if (block) return createObjectOutline(range, block);
    const plan = outlineTextPlan(range);
    if (!plan) return false;
    const { first, last, previousBreak, titleBreak, suffixBreak } = plan;

    return editOutline(range, () => {
      if (suffixBreak) splitOutlineBlock(last, suffixBreak);
      const title = previousBreak ? splitOutlineBlock(first, previousBreak) : first;
      let end = first === last ? title : last;
      if (titleBreak && titleBreak !== suffixBreak) {
        const remaining = splitOutlineBlock(title, titleBreak);
        if (end === title) end = remaining;
      }

      const { section, summary, body } = newOutlineSection();
      for (const attr of Array.from(title.attributes)) summary.setAttribute(attr.name, attr.value);
      summary.dataset.docsetsTitleTag = title.localName;
      summary.append(...title.childNodes);
      const after = end.nextSibling;
      for (let child = title.nextSibling; child && child !== after;) {
        const next = child.nextSibling;
        body.appendChild(child);
        child = next;
      }
      title.replaceWith(section);
    });
  }

  function unwrapOutline(section, range) {
    const summary = section?.querySelector(':scope > summary');
    const body = section?.querySelector(':scope > ' + outlineBody);
    if (!summary || !body) return false;
    if (summary.attributes.length === 0 &&
        summary.innerHTML === section.dataset.docsetsSectionDefaultTitle) {
      if (summary.contains(range?.startContainer)) {
        range.setStart(body, 0);
      }
      return editOutline(range, () => section.replaceWith(...body.childNodes));
    }
    return editOutline(range, () => {
      const tag = summary.dataset.docsetsTitleTag || 'p';
      const title = document.createElement(outlineTitleTags.test(tag.toUpperCase()) ? tag : 'p');
      for (const attr of Array.from(summary.attributes))
        if (attr.name !== 'data-docsets-title-tag') title.setAttribute(attr.name, attr.value);
      title.append(...summary.childNodes);
      section.replaceWith(title, ...body.childNodes);
    });
  }

  function runOutline(command, range = outlineSelection()) {
    if (command === 'create') return createOutline(range);
    const section = outlineElement(range?.startContainer)?.closest(outlineSelector);
    if (command === 'unwrap') return unwrapOutline(section, range);
    const sections = command === 'toggle' ? (section ? [section] : []) :
      Array.from(editor.editor.querySelectorAll(outlineSelector));
    if (!sections.length) return false;
    const fold = command === 'collapse' ||
      ((command === 'toggle' || command === 'toggleAll') &&
        sections.every(node => !foldedSections.has(node.dataset.docsetsSection)));
    for (const node of sections) {
      if (fold) foldedSections.add(node.dataset.docsetsSection);
      else foldedSections.delete(node.dataset.docsetsSection);
    }
    if (fold && range) {
      const enclosing = sections.find(node =>
        node.querySelector(':scope > ' + outlineBody)?.contains(range.startContainer));
      if (enclosing) {
        const caret = document.createRange();
        caret.selectNodeContents(enclosing.querySelector(':scope > summary'));
        caret.collapse(true);
        restoreRange(caret);
      }
    }
    updateOutlineState();
    return true;
  }

  window.docsetsGetOutlineContextMenu = () => {
    const range = contextOutlineRange;
    if (!range || !editor.editor.contains(range.commonAncestorContainer)) return null;
    const current = outlineElement(range.startContainer)?.closest(outlineSelector);
    const hasSections = !!editor.editor.querySelector(outlineSelector);
    const canCreate = !!(outlineObject(range) || outlineTextPlan(range));
    return Object.entries(outlineMenuLabels).map(([command, label]) => ({
      command, label, enabled: command === 'create' ? canCreate :
        command === 'unwrap' || command === 'toggle' ? !!current : hasSections
    }));
  };

  window.docsetsRunOutlineContextCommand = command => {
    const range = contextOutlineRange;
    contextOutlineRange = null;
    if (!range || !editor.editor.contains(range.commonAncestorContainer)) return false;
    return runOutline(command, range);
  };

  function handleOutlineKey(event) {
    if (event.key === 'Control') return false;
    const previous = outlineChordUntil;
    outlineChordUntil = 0;
    if (!event.ctrlKey || event.altKey || event.shiftKey || event.metaKey) return false;
    const code = event.code || 'Key' + String(event.key || '').toUpperCase();
    const command = outlineCommands[code];
    if (previous > Date.now() && command) {
      runOutline(command.command);
      return true;
    }
    if (code !== 'KeyM') return false;
    outlineChordUntil = Date.now() + 2000;
    return true;
  }

  let noteCodeEnabled = false;
  let noteCodeActive = false;
  let noteCodeRequest = 0;
  let noteCodeRanges = [];

  function clearNoteCode() {
    noteCodeActive = false;
    noteCodeRequest++;
    noteCodeRanges = [];
    window.CSS?.highlights?.delete('docsets-note-code');
  }

  function startNoteCodeLookup(editable) {
    if (!noteCodeEnabled || noteCodeActive) return;
    noteCodeActive = true;
    const request = ++noteCodeRequest;
    const names = new Set();
    let runs = [];
    let text = '';
    function scanLine() {
      const identifiers = /[\p{L}_][\p{L}\p{M}\p{N}_]*(?:\.[\p{L}_][\p{L}\p{M}\p{N}_]*)*/gu;
      let match;
      let runIndex = 0;
      while (noteCodeRanges.length < 500 && (match = identifiers.exec(text))) {
        let end = identifiers.lastIndex;
        if (text[end] === '<') end = noteCodeSuffixEnd(text, end, '<', '>');
        if (end < 0) break;
        if (text[end] === '(') end = noteCodeSuffixEnd(text, end, '(', ')');
        if (end < 0) break;
        identifiers.lastIndex = end;
        const name = text.slice(match.index, end);
        if (names.size >= 96 && !names.has(name)) continue;
        while (runs[runIndex].end <= match.index) runIndex++;
        const first = runs[runIndex];
        while (runs[runIndex].end < end) runIndex++;
        const last = runs[runIndex];
        const range = document.createRange();
        range.setStart(first.node, match.index - first.start);
        range.setEnd(last.node, end - last.start);
        names.add(name);
        noteCodeRanges.push({ name, range });
      }
      runs = [];
      text = '';
    }

    function visit(parent) {
      for (const node of parent.childNodes) {
        if (noteCodeRanges.length >= 500) break;
        if (node.nodeType === Node.TEXT_NODE && node.length) {
          const start = text.length;
          text += node.data;
          runs.push({ node, start, end: text.length });
        } else if (node.nodeType === Node.ELEMENT_NODE) {
          if (node.matches('a, br, [contenteditable="false"], script, style')) {
            scanLine();
            continue;
          }
          const block = lineBlock.test(node.nodeName);
          if (block) scanLine();
          visit(node);
          if (block) scanLine();
        }
      }
    }
    visit(editable);
    scanLine();
    if (names.size) send({ type: 'noteCodeNames', request, names: Array.from(names) });
  }

  function noteCodeSuffixEnd(text, start, open, close) {
    let depth = 1;
    for (let index = start + 1; index < text.length; index++) {
      const character = text[index];
      if (character === open) depth++;
      else if (character === close && --depth === 0) return index + 1;
      else if (character === '\n' || character === '\r' || character === ';') return -1;
    }
    return -1;
  }

  window.docsetsSetNoteCodeNavigation = enabled => {
    noteCodeEnabled = !!enabled;
    if (!noteCodeEnabled) clearNoteCode();
  };

  window.docsetsHighlightNoteCode = (request, names) => {
    if (!noteCodeActive || request !== noteCodeRequest || !window.CSS?.highlights || !window.Highlight) return;
    const matches = new Set(names || []);
    const ranges = noteCodeRanges.filter(item => matches.has(item.name)).map(item => item.range);
    CSS.highlights.set('docsets-note-code', new Highlight(...ranges));
  };

  function requestMetafilePreview(item) {
    if (!item) return;
    const image = item.querySelector(':scope > img');
    const width = Math.max(1, Math.round(Number(item.getAttribute('data-docsets-width')) ||
      (image && (image.getBoundingClientRect().width || image.width)) || 1));
    const height = Math.max(1, Math.round(Number(item.getAttribute('data-docsets-height')) ||
      (image && (image.getBoundingClientRect().height || image.height)) || 1));
    const version = Number(item.getAttribute('data-docsets-renderer-version')) || 0;
    const valid = image && image.complete && image.naturalWidth >= width * METAFILE_DENSITY &&
      image.naturalHeight >= height * METAFILE_DENSITY && version === METAFILE_RENDERER_VERSION;
    item.classList.toggle('docsets-metafile-placeholder', !valid);
    if (valid) return;
    if (image && !image.complete) {
      if (!image.dataset.docsetsMetafileWatch) {
        image.dataset.docsetsMetafileWatch = '1';
        image.addEventListener('load', () => requestMetafilePreview(item), { once: true });
        image.addEventListener('error', () => requestMetafilePreview(item), { once: true });
      }
      return;
    }
    const assetId = item.getAttribute('data-docsets-asset-id') || '';
    const originalSrc = item.getAttribute('data-docsets-original-src') || '';
    const key = assetId + '|' + width + 'x' + height + '|v' + METAFILE_RENDERER_VERSION;
    if (!assetId || !originalSrc || pendingMetafilePreviews.has(key)) return;
    pendingMetafilePreviews.add(key);
    send({ type: 'metafilePreview', assetId, originalSrc,
      format: item.getAttribute('data-docsets-original-format') || '', width, height });
  }

  function scheduleMetafileChecks(delay) {
    clearTimeout(metafileCheckTimer);
    metafileCheckTimer = setTimeout(() => {
      metafileCheckTimer = 0;
      if (editor) editor.editor.querySelectorAll('.docsets-metafile').forEach(requestMetafilePreview);
    }, Math.max(0, delay || 0));
  }

  function clearSyntaxHighlights() {
    if (!window.CSS || !CSS.highlights) return;
    syntaxHighlightNames.forEach(name => CSS.highlights.delete(name));
    syntaxHighlightNames.clear();
  }

  function codeLanguage(code) {
    const className = String(code.className || '');
    const match = /(?:^|\s)language-([a-z0-9_+-]+)/i.exec(className);
    if (match) return match[1].toLowerCase();
    const parent = code.closest('pre');
    return String(parent && parent.getAttribute('data-language') || 'plaintext').toLowerCase();
  }

  function collectTokenRanges(token, offset, result, inheritedType) {
    if (typeof token === 'string') return offset + token.length;
    if (Array.isArray(token)) {
      token.forEach(child => { offset = collectTokenRanges(child, offset, result, inheritedType); });
      return offset;
    }
    if (!token || token.content == null) return offset;
    const start = offset;
    offset = collectTokenRanges(token.content, offset, result, token.type || inheritedType);
    const type = token.type || inheritedType;
    if (type && offset > start) result.push({ start, end: offset, type });
    return offset;
  }

  function textPosition(nodes, absoluteOffset) {
    let offset = Math.max(0, absoluteOffset);
    for (const node of nodes) {
      const length = node.data.length;
      if (offset <= length) return { node, offset };
      offset -= length;
    }
    const last = nodes[nodes.length - 1];
    return last ? { node: last, offset: last.data.length } : null;
  }

  function applySyntaxHighlights() {
    clearSyntaxHighlights();
    if (!editor || !window.Prism || !window.Highlight ||
        !window.CSS || !CSS.highlights) return false;

    const grouped = new Map();
    editor.editor.querySelectorAll('pre > code').forEach(code => {
      const language = codeLanguage(code);
      const grammar = Prism.languages[language] ||
        (language === 'html' ? Prism.languages.markup : null);
      if (!grammar) return;

      const text = code.textContent || '';
      const tokenRanges = [];
      collectTokenRanges(Prism.tokenize(text, grammar), 0, tokenRanges, null);
      const walker = document.createTreeWalker(code, NodeFilter.SHOW_TEXT);
      const nodes = [];
      let node;
      while ((node = walker.nextNode())) nodes.push(node);

      tokenRanges.forEach(item => {
        const start = textPosition(nodes, item.start);
        const end = textPosition(nodes, item.end);
        if (!start || !end) return;
        const range = document.createRange();
        range.setStart(start.node, start.offset);
        range.setEnd(end.node, end.offset);
        const type = String(item.type).replace(/[^a-z0-9_-]/gi, '-').toLowerCase();
        if (!grouped.has(type)) grouped.set(type, []);
        grouped.get(type).push(range);
      });
    });

    grouped.forEach((ranges, type) => {
      const name = 'docsets-code-' + type;
      CSS.highlights.set(name, new Highlight(...ranges));
      syntaxHighlightNames.add(name);
    });
    return true;
  }

  function scheduleSyntaxHighlight(delay) {
    clearTimeout(syntaxHighlightTimer);
    if (syntaxHighlightFrame) cancelAnimationFrame(syntaxHighlightFrame);
    syntaxHighlightTimer = setTimeout(() => {
      // Jodit нормализует текстовые узлы после собственного обработчика события.
      // Строим Range только на окончательной версии DOM в следующем кадре.
      syntaxHighlightFrame = requestAnimationFrame(() => {
        syntaxHighlightFrame = 0;
        applySyntaxHighlights();
      });
    }, Math.max(0, Number(delay) || 0));
  }

  const clipboardTokenStyles = {
    comment: 'color:#008000;font-style:italic',
    prolog: 'color:#808080',
    doctype: 'color:#808080',
    cdata: 'color:#808080',
    punctuation: 'color:#303030',
    property: 'color:#098658',
    tag: 'color:#800000',
    boolean: 'color:#0000ff',
    number: 'color:#098658',
    constant: 'color:#098658',
    symbol: 'color:#098658',
    selector: 'color:#800000',
    'attr-name': 'color:#ff0000',
    string: 'color:#a31515',
    char: 'color:#a31515',
    builtin: 'color:#267f99',
    operator: 'color:#303030',
    entity: 'color:#303030',
    url: 'color:#303030',
    atrule: 'color:#0000ff',
    'attr-value': 'color:#0000ff',
    keyword: 'color:#0000ff;font-weight:600',
    function: 'color:#795e26',
    'class-name': 'color:#267f99',
    regex: 'color:#811f3f',
    important: 'color:#0000ff;font-weight:600',
    variable: 'color:#001080'
  };

  function buildCodeClipboardHtml(source, language) {
    const normalizedLanguage = String(language || 'plaintext').toLowerCase();
    const grammar = window.Prism && (Prism.languages[normalizedLanguage] ||
      (normalizedLanguage === 'html' ? Prism.languages.markup : null));
    const highlighted = grammar
      ? Prism.highlight(String(source || ''), grammar, normalizedLanguage)
      : escapeHtml(source || '');
    const template = document.createElement('template');
    template.innerHTML = highlighted;
    template.content.querySelectorAll('span.token').forEach(span => {
      const tokenClass = Array.from(span.classList).find(name => name !== 'token');
      const style = clipboardTokenStyles[tokenClass];
      if (style) span.setAttribute('style', style);
      span.removeAttribute('class');
    });

    // Word надёжнее сохраняет отступы в HTML-буфере, когда они представлены
    // не только CSS white-space, но также NBSP и явными BR.
    const walker = document.createTreeWalker(template.content, NodeFilter.SHOW_TEXT);
    const textNodes = [];
    let node;
    while ((node = walker.nextNode())) textNodes.push(node);
    textNodes.forEach(textNode => {
      const fragment = document.createDocumentFragment();
      const lines = String(textNode.data || '').split('\n');
      lines.forEach((line, index) => {
        if (index) fragment.appendChild(document.createElement('br'));
        fragment.appendChild(document.createTextNode(
          line.replace(/\t/g, '\u00a0\u00a0\u00a0\u00a0').replace(/ /g, '\u00a0')));
      });
      textNode.replaceWith(fragment);
    });

    const container = document.createElement('div');
    container.appendChild(template.content.cloneNode(true));
    return '<pre style="margin:0;padding:8px 10px;border:1px solid #d0d0d0;' +
      'background:#f6f8fa;color:#303030;white-space:pre-wrap;' +
      'font-family:Consolas,&quot;Courier New&quot;,monospace;font-size:10pt;' +
      'line-height:1.35"><code>' + container.innerHTML + '</code></pre>';
  }

  function closestCode(node) {
    const element = node && node.nodeType === Node.ELEMENT_NODE
      ? node
      : node && node.parentElement;
    return element && element.closest ? element.closest('pre > code') : null;
  }

  function fromEditorLink(target) {
    if (!target) return '';
    try {
      const uri = new URL(target, window.location.href);
      if (uri.hostname.toLowerCase() !== 'docsets.local') return uri.href;
      const parts = uri.pathname.replace(/^\/+/, '').split('/');
      if (parts.length < 2 || !/^(symbol|bookmark|file)$/i.test(parts[0])) return uri.href;
      return parts[0].toLowerCase() + ':' + decodeURIComponent(parts.slice(1).join('/')) +
        (uri.hash ? decodeURIComponent(uri.hash) : '');
    } catch (_) {
      return target;
    }
  }

  function scheduleContentUpdate() {
    clearTimeout(contentTimer);
    contentTimer = setTimeout(() => send({ type: 'content', html: currentHtml() }), 250);
  }

  function readImage(file, requestId) {
    const reader = new FileReader();
    reader.onerror = () => {
      const marker = document.querySelector('[data-docsets-image-request="' + requestId + '"]');
      if (marker) marker.remove();
      send({ type: 'error', message: 'Не удалось прочитать изображение ' + (file.name || '') });
    };
    reader.onload = () => {
      const value = String(reader.result || '');
      send({
        type: 'image',
        requestId,
        mime: imageMime(file) || 'image/png',
        name: file.name || 'clipboard.png',
        data: value.substring(value.indexOf(',') + 1)
      });
    };
    reader.readAsDataURL(file);
  }

  function insertImageFiles(files) {
    const images = Array.from(files || []).filter(file =>
      file && imageMime(file));
    if (!images.length || !editor) return false;
    images.forEach(file => {
      const requestId = 'jodit-image-' + (++requestNumber);
      editor.s.insertHTML(
        '<span class="docsets-image-pending" contenteditable="false" ' +
        'data-docsets-image-request="' + requestId + '">Изображение…</span>');
      readImage(file, requestId);
    });
    return true;
  }

  function imageMime(file) {
    if ((file.type || '').toLowerCase().startsWith('image/')) return file.type;
    const extension = /\.(png|jpe?g|gif|webp|bmp|ico|avif|svg)$/i.exec(file.name || '');
    if (!extension) return '';
    const type = extension[1].toLowerCase();
    return 'image/' + (type === 'jpg' ? 'jpeg' : type === 'svg' ? 'svg+xml' : type);
  }

  function reserveAttachment(name) {
    const id = 'docsets-file-' + (++requestNumber);
    editor.s.insertHTML('<span class="docsets-image-pending" contenteditable="false" ' +
      'data-docsets-file-request="' + id + '">' + escapeHtml(name) + '…</span>');
    return id;
  }

  function insertDroppedFiles(files) {
    const items = Array.from(files || []).filter(Boolean);
    if (!editor || !items.length) return false;
    items.forEach(file => {
      if (imageMime(file)) {
        insertImageFiles([file]);
        return;
      }
      const requestId = reserveAttachment(file.name);
      if (file.size > 32 * 1024 * 1024) {
        window.docsetsFailFileAttachment(requestId, 'Максимальный размер файла — 32 МиБ.');
        return;
      }
      const reader = new FileReader();
      reader.onerror = () => window.docsetsFailFileAttachment(requestId, 'Не удалось прочитать файл.');
      reader.onload = () => {
        const value = String(reader.result || '');
        send({ type: 'fileAttachment', requestId, name: file.name,
          data: value.substring(value.indexOf(',') + 1) });
      };
      reader.readAsDataURL(file);
    });
    return true;
  }

  function restoreRange(range) {
    if (!range) return;
    try {
      const selection = window.getSelection();
      selection.removeAllRanges();
      selection.addRange(range);
    } catch (_) { }
  }

  function insertHtmlAndSelect(html) {
    if (!editor) return false;
    const markerId = 'docsets-insert-' + (++requestNumber);
    editor.s.insertHTML(
      '<span data-docsets-insert-start="' + markerId + '"></span>' +
      (html || '') +
      '<span data-docsets-insert-end="' + markerId + '"></span>');

    const start = editor.editor.querySelector(
      '[data-docsets-insert-start="' + markerId + '"]');
    const end = editor.editor.querySelector(
      '[data-docsets-insert-end="' + markerId + '"]');
    if (start && end) {
      const range = document.createRange();
      range.setStartAfter(start);
      range.setEndBefore(end);
      const selection = window.getSelection();
      selection.removeAllRanges();
      selection.addRange(range);
      start.remove();
      end.remove();
    }
    editor.synchronizeValues();
    editor.focus();
    return true;
  }

  function insertFormattedHtml(html, plainText) {
    if (insertCopiedLink(html)) return;
    lastPastedPlainText = plainText == null ? null : String(plainText);
    insertHtmlAndSelect(html);
  }

  function insertCopiedLink(html) {
    if (!/data-docsets-copy-link|embedded-v1:/i.test(html) &&
        !/embedded-v1%3a/i.test(html)) return false;
    const template = document.createElement('template');
    const fragment = /<!--StartFragment-->([\s\S]*?)<!--EndFragment-->/i.exec(html);
    template.innerHTML = fragment ? fragment[1] : html;
    const nodes = Array.from(template.content.childNodes).filter(node =>
      node.nodeType !== Node.COMMENT_NODE && node.nodeName !== 'META' &&
      (node.nodeType !== Node.TEXT_NODE || node.textContent.trim()));
    if (nodes.length !== 1 || nodes[0].nodeName !== 'A') return false;
    const anchor = nodes[0];
    const href = anchor.getAttribute('href') || '';
    const target = fromEditorLink(href);
    const embedded = /^bookmark:embedded-v1:([a-z0-9_-]+)$/i.exec(target);
    if (embedded) {
      const inserted = window.docsetsInsertEmbeddedBookmarkLink({
        href: 'https://docsets.local/bookmark/embedded-v1',
        bookmark: embedded[1]
      });
      if (inserted) lastPastedPlainText = null;
      return inserted;
    }
    if (anchor.getAttribute('data-docsets-copy-link') !== '1' ||
        !/^(symbol|file|bookmark):/i.test(target) ||
        !/^https:\/\/docsets\.local\//i.test(href)) return false;
    const inserted = window.docsetsInsertResolvedLink({ href, caption: anchor.textContent });
    if (inserted) lastPastedPlainText = null;
    return inserted;
  }

  function insertFormattedHtmlWithImages(html, plainText, files) {
    const images = Array.from(files || []).filter(file =>
      file && (!file.type || file.type.toLowerCase().startsWith('image/')));
    if (!images.length) {
      insertFormattedHtml(html, plainText);
      return;
    }

    const template = document.createElement('template');
    template.innerHTML = html || '';
    const targets = Array.from(template.content.querySelectorAll('img'));
    images.forEach((file, index) => {
      const target = targets[index];
      if (!target) return;
      const requestId = 'jodit-image-' + (++requestNumber);
      target.setAttribute('data-docsets-image-request', requestId);
      target.setAttribute('data-docsets-original-src', target.getAttribute('src') || '');
      target.removeAttribute('src');
      readImage(file, requestId);
    });
    insertFormattedHtml(template.innerHTML, plainText);
  }

  function insertPlainText(text) {
    if (!editor) return;
    lastPastedPlainText = String(text || '');
    insertHtmlAndSelect(
      '<span class="docsets-pasted-plain">' +
      escapeHtml(lastPastedPlainText) +
      '</span>');
  }

  function insertPastedUrl(text) {
    const address = text.trim();
    if (!/^https?:\/\/[^\s<>"\\]+$/i.test(address)) return false;
    try { new URL(address); } catch (_) { return false; }

    const range = editorRange();
    if (range && (outlineElement(range.startContainer)?.closest('pre, a') ||
        outlineElement(range.endContainer)?.closest('pre, a'))) return false;
    const escaped = escapeHtml(address);
    lastPastedPlainText = address;
    return insertHtmlAndSelect('<a href="' + escaped + '">' + escaped + '</a>');
  }

  const indentWidth = 4;
  const paragraphIndent = 24;
  const pointsPerUnit = { pt: 1, px: 0.75, pc: 12, in: 72, cm: 72 / 2.54, mm: 72 / 25.4 };
  const lineBlock = /^(ADDRESS|BLOCKQUOTE|DETAILS|DIV|H[1-6]|LI|OL|P|PRE|SECTION|SUMMARY|TABLE|TBODY|TD|TH|TR|UL)$/;

  function collectIndentLines(root) {
    const lines = [];
    function collect(block) {
      const code = block.nodeName === 'PRE';
      if (code && block.childNodes.length === 1 && block.firstChild.nodeName === 'CODE')
        block = block.firstChild;
      let start = [block, 0];
      let hasContent = false;
      let afterBreak = false;
      let previousBreak = null;
      function emit(end, nextBreak = null) {
        const range = document.createRange();
        range.setStart(...start);
        range.setEnd(...end);
        lines.push({ range, code, block, previousBreak, nextBreak });
        hasContent = false;
      }
      function visit(parent) {
        Array.from(parent.childNodes).forEach((node, index) => {
          if (!code && node.nodeType === Node.ELEMENT_NODE && lineBlock.test(node.nodeName)) {
            if (hasContent || afterBreak) emit([parent, index]);
            collect(node);
            start = [parent, index + 1];
            afterBreak = false;
            previousBreak = null;
          } else if (node.nodeName === 'BR') {
            emit([parent, index], node);
            start = [parent, index + 1];
            afterBreak = true;
            previousBreak = node;
          } else if (node.nodeType === Node.TEXT_NODE) {
            if (code) {
              const breaks = /\r\n|\r|\n/g;
              let match;
              while ((match = breaks.exec(node.data))) {
                emit([node, match.index]);
                start = [node, breaks.lastIndex];
                afterBreak = true;
              }
            }
            hasContent = hasContent || node.length > 0;
          } else if (node.nodeType === Node.ELEMENT_NODE) {
            if (node.firstChild) visit(node);
            else hasContent = true;
          }
        });
      }
      visit(block);
      if (hasContent || afterBreak || !block.firstChild) emit([block, block.childNodes.length]);
    }
    collect(root);
    return lines;
  }

  function hasLineContent(range) {
    if (range.toString().length) return true;
    return !!range.cloneContents().querySelector('img, br, input, video, audio, hr');
  }

  function sameLineStart(line, node, offset, allowIndent = false) {
    if (line.comparePoint(node, offset) !== 0) return false;
    const prefix = line.cloneRange();
    prefix.setEnd(node, offset);
    return allowIndent ? /^[ \t]*$/.test(prefix.toString()) : !hasLineContent(prefix);
  }

  function indentSpan(line) {
    const node = line.startContainer.childNodes[line.startOffset];
    return node && node.nodeType === Node.ELEMENT_NODE && node.matches('span[data-docsets-indent]')
      ? node : null;
  }

  function paragraphIndentPoints(block) {
    const match = /^(\d*\.?\d+)(pt|px|pc|in|cm|mm)$/.exec(block.style.marginLeft);
    return match ? Number(match[1]) * pointsPerUnit[match[2]] : 0;
  }

  function htmlIndentPoints(block, span) {
    const legacy = span ? Number(span.dataset.docsetsIndent) : 0;
    return paragraphIndentPoints(block) + (Number.isSafeInteger(legacy) && legacy > 0
      ? legacy * paragraphIndent : 0);
  }

  function indentedSelectionText(selected, root) {
    if (selected.collapsed || !root.querySelector('[style*="margin" i], [data-docsets-indent]'))
      return null;
    let hasIndent = false;
    const text = [];
    for (const { range, code, block } of collectIndentLines(root)) {
      const start = range.comparePoint(selected.startContainer, selected.startOffset);
      const end = range.comparePoint(selected.endContainer, selected.endOffset);
      if (start > 0 || end < 0) continue;

      const line = range.cloneRange();
      if (start === 0) line.setStart(selected.startContainer, selected.startOffset);
      if (end === 0) line.setEnd(selected.endContainer, selected.endOffset);
      const points = code ? 0 : htmlIndentPoints(block, indentSpan(range));
      const includesStart = start < 0 ||
        sameLineStart(range, selected.startContainer, selected.startOffset);
      const endsAtStart = end === 0 &&
        sameLineStart(range, selected.endContainer, selected.endOffset);
      const spaces = includesStart && !endsAtStart
        ? Math.min(4000, Math.round(points * indentWidth / paragraphIndent)) : 0;
      if (spaces) hasIndent = true;
      text.push(' '.repeat(spaces) + line.toString());
    }
    return hasIndent ? text.join('\n') : null;
  }

  function selectionClipboardHtml(range) {
    const container = document.createElement('div');
    const common = range.commonAncestorContainer;
    const element = common.nodeType === Node.ELEMENT_NODE ? common : common.parentElement;
    const paragraph = element.closest('p');
    let fragment = range.cloneContents();
    if (paragraph && paragraphIndentPoints(paragraph)) {
      for (let node = element; node && paragraph.contains(node); node = node.parentElement) {
        const wrapper = node.cloneNode(false);
        wrapper.removeAttribute('id');
        wrapper.appendChild(fragment);
        fragment = wrapper;
      }
    }
    container.appendChild(fragment);
    return container.innerHTML;
  }

  function splitParagraph(paragraph, separator) {
    const tail = document.createRange();
    tail.setStartAfter(separator);
    tail.setEnd(paragraph, paragraph.childNodes.length);
    const following = paragraph.cloneNode(false);
    following.removeAttribute('id');
    following.appendChild(tail.extractContents());
    separator.remove();
    if (!paragraph.firstChild) paragraph.appendChild(document.createElement('br'));
    if (!following.firstChild) following.appendChild(document.createElement('br'));
    paragraph.after(following);
    return following;
  }

  function changeHtmlIndent(edit, reverse) {
    const { range, block, span, previousBreak, nextBreak, points } = edit;
    let paragraph = block;
    if (block.nodeName === 'P') {
      if (nextBreak && block.contains(nextBreak)) {
        const tail = document.createRange();
        tail.setStartAfter(nextBreak);
        tail.setEnd(block, block.childNodes.length);
        if (hasLineContent(tail)) splitParagraph(block, nextBreak);
      }
      if (previousBreak && block.contains(previousBreak))
        paragraph = splitParagraph(block, previousBreak);
    } else {
      paragraph = document.createElement('p');
      paragraph.appendChild(range.extractContents());
      range.insertNode(paragraph);
      if (nextBreak && nextBreak.isConnected) nextBreak.remove();
      if (previousBreak && previousBreak.isConnected) previousBreak.remove();
    }

    if (span && span.isConnected) span.replaceWith(...span.childNodes);
    const next = Math.max(0, points + (reverse ? -paragraphIndent : paragraphIndent));
    paragraph.style.marginLeft = next ? Number(next.toFixed(3)) + 'pt' : '';
    if (!paragraph.getAttribute('style')) paragraph.removeAttribute('style');
  }

  function codeIndentLength(line) {
    const leading = /^( {1,4}|\t)/.exec(line.toString());
    return leading ? leading[0].length : 0;
  }

  function removeCodeIndent(line, count) {
    const root = line.commonAncestorContainer;
    const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    const pieces = [];
    for (let node = root.nodeType === Node.TEXT_NODE ? root : walker.nextNode();
         node && count > 0; node = walker.nextNode()) {
      if (!line.intersectsNode(node)) continue;
      const offset = node === line.startContainer ? line.startOffset : 0;
      const length = Math.min(count, node.length - offset);
      if (length > 0) pieces.push({ node, offset, length });
      count -= length;
    }
    pieces.forEach(({ node, offset, length }) => node.deleteData(offset, length));
  }

  function changeLineIndent(selection, reverse, consumeWithoutEdits = true) {
    if (!selection || selection.rangeCount !== 1) return false;
    const selected = selection.getRangeAt(0);
    const root = editor.editor;
    if (!root.isContentEditable || !root.contains(selected.commonAncestorContainer)) return false;
    const lines = collectIndentLines(root).filter(({ range, code, block }) => {
      if (block.nodeName === 'SUMMARY') return false;
      if (selected.collapsed)
        return sameLineStart(range, selected.startContainer, selected.startOffset, code);
      if (range.comparePoint(selected.startContainer, selected.startOffset) === 1 ||
          range.comparePoint(selected.endContainer, selected.endOffset) === -1 ||
          sameLineStart(range, selected.endContainer, selected.endOffset)) return false;
      if (range.comparePoint(selected.startContainer, selected.startOffset) !== 0) return true;
      const suffix = range.cloneRange();
      suffix.setStart(selected.startContainer, selected.startOffset);
      return range.collapsed || hasLineContent(suffix);
    });
    if (!lines.length) return false;
    const edits = lines.map(({ range, code, block, previousBreak, nextBreak }) => ({
      range, code, block, previousBreak, nextBreak, span: code ? null : indentSpan(range),
      points: code ? 0 : htmlIndentPoints(block, indentSpan(range)),
      count: code && reverse ? codeIndentLength(range) : 0
    })).filter(edit => !reverse || edit.points || edit.count);
    if (!edits.length) return consumeWithoutEdits;

    editor.history.updateStack();
    editor.s.save();
    try {
      edits.reverse().forEach(edit => {
        const { range, code, count } = edit;
        if (!code) changeHtmlIndent(edit, reverse);
        else if (reverse) removeCodeIndent(range, count);
        else {
          range.collapse(true);
          range.insertNode(document.createTextNode(' '.repeat(indentWidth)));
        }
      });
    } finally {
      editor.s.restore();
    }
    editor.synchronizeValues();
    editor.history.updateStack();
    return true;
  }

  const escapeHtml = value => String(value || '').replace(/[&<>"']/g, character =>
    ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[character]);

  function selectedCodeText(selection) {
    if (!selection || !selection.rangeCount || selection.isCollapsed) return '';
    const range = selection.getRangeAt(0);
    const startCode = closestCode(range.startContainer);
    const endCode = closestCode(range.endContainer);
    if (startCode && startCode === endCode) return selection.toString();

    const fragment = range.cloneContents();
    const blockNames = new Set([
      'ADDRESS', 'ARTICLE', 'ASIDE', 'BLOCKQUOTE', 'DIV', 'FIGCAPTION', 'FIGURE',
      'FOOTER', 'H1', 'H2', 'H3', 'H4', 'H5', 'H6', 'HEADER', 'LI', 'MAIN',
      'NAV', 'OL', 'P', 'PRE', 'SECTION', 'TABLE', 'TBODY', 'TD', 'TH', 'TR', 'UL'
    ]);
    const lines = [''];
    const appendLineBreak = () => {
      if (lines[lines.length - 1] !== '') lines.push('');
    };
    const appendText = (value, margin) => {
      const normalized = String(value || '').replace(/\r\n?/g, '\n').replace(/\u00a0/g, ' ');
      if (!normalized || (/^\s+$/.test(normalized) && /\n/.test(normalized))) return;
      normalized.split('\n').forEach((part, index) => {
        if (index) lines.push('');
        if (!part) return;
        const current = lines.length - 1;
        if (!lines[current]) lines[current] = ' '.repeat(Math.max(0, Math.round(margin / 6)));
        lines[current] += part;
      });
    };
    const visit = (node, inheritedMargin) => {
      if (node.nodeType === Node.TEXT_NODE) {
        appendText(node.data, inheritedMargin);
        return;
      }
      if (node.nodeType !== Node.ELEMENT_NODE && node.nodeType !== Node.DOCUMENT_FRAGMENT_NODE)
        return;
      if (node.nodeType === Node.ELEMENT_NODE && node.nodeName === 'BR') {
        appendLineBreak();
        return;
      }

      const isElement = node.nodeType === Node.ELEMENT_NODE;
      const isBlock = isElement && blockNames.has(node.nodeName);
      const ownMargin = isElement ? Math.max(0, parseFloat(node.style.marginLeft) || 0) : 0;
      const margin = inheritedMargin + ownMargin;
      if (isBlock) appendLineBreak();
      Array.from(node.childNodes || []).forEach(child => visit(child, margin));
      if (isBlock) appendLineBreak();
    };
    visit(fragment, 0);
    while (lines.length && lines[0] === '') lines.shift();
    while (lines.length && lines[lines.length - 1] === '') lines.pop();
    return lines.join('\n');
  }

  function insertCodeBlock(language, source) {
    if (!editor) return false;
    const normalizedLanguage = String(language || 'plaintext')
      .toLowerCase()
      .replace(/[^a-z0-9_+-]/g, '') || 'plaintext';
    const selection = window.getSelection();
    const code = source == null
      ? (lastPastedPlainText != null
        ? lastPastedPlainText
        : selectedCodeText(selection))
      : String(source);
    lastPastedPlainText = null;
    editor.s.insertHTML(
      '<pre class="docsets-code-block" data-language="' + escapeHtml(normalizedLanguage) + '">' +
      '<code class="language-' + escapeHtml(normalizedLanguage) + '">' +
      escapeHtml(code || 'код') +
      '</code></pre><p><br></p>');
    editor.synchronizeValues();
    editor.focus();
    return true;
  }

  function addCodeLanguageSelector() {
    const toolbar = editor && editor.container
      ? editor.container.querySelector('.jodit-toolbar__collection')
      : null;
    if (!toolbar) return;

    const wrapper = document.createElement('span');
    wrapper.className = 'docsets-code-language';
    wrapper.title = 'Вставить блок кода с указанием языка';
    const select = document.createElement('select');
    select.setAttribute('aria-label', 'Язык блока кода');
    [
      ['', 'Код…'],
      ['csharp', 'C#'],
      ['javascript', 'JavaScript'],
      ['typescript', 'TypeScript'],
      ['json', 'JSON'],
      ['sql', 'SQL'],
      ['xml', 'XML / HTML'],
      ['css', 'CSS'],
      ['python', 'Python'],
      ['powershell', 'PowerShell'],
      ['bash', 'Bash'],
      ['plaintext', 'Обычный текст']
    ].forEach(([value, caption]) => {
      const option = document.createElement('option');
      option.value = value;
      option.textContent = caption;
      select.appendChild(option);
    });

    let savedRange = null;
    select.addEventListener('pointerdown', () => {
      const selection = window.getSelection();
      savedRange = selection && selection.rangeCount
        ? selection.getRangeAt(0).cloneRange()
        : null;
    });
    select.addEventListener('change', () => {
      const language = select.value;
      select.value = '';
      if (!language) return;
      restoreRange(savedRange);
      insertCodeBlock(language);
      savedRange = null;
    });
    wrapper.appendChild(select);
    toolbar.appendChild(wrapper);
  }

  function closePasteOptions() {
    if (!pasteOptions) return;
    pasteOptions.remove();
    pasteOptions = null;
  }

  function showPasteOptions(html, text, files) {
    closePasteOptions();
    const selection = window.getSelection();
    const range = selection && selection.rangeCount
      ? selection.getRangeAt(0).cloneRange()
      : null;
    let rect = null;
    try { rect = range && range.getBoundingClientRect(); } catch (_) { }

    const menu = document.createElement('div');
    menu.className = 'docsets-paste-options';
    menu.setAttribute('role', 'menu');
    menu.setAttribute('aria-label', 'Параметры вставки');

    const add = (caption, title, action) => {
      const button = document.createElement('button');
      button.type = 'button';
      button.textContent = caption;
      button.title = title;
      button.addEventListener('click', event => {
        event.preventDefault();
        event.stopPropagation();
        closePasteOptions();
        restoreRange(range);
        action();
        editor.focus();
      });
      menu.appendChild(button);
      return button;
    };

    const formatted = add('С форматированием', 'Вставить HTML: таблицы, цвета и шрифты', () =>
      insertFormattedHtmlWithImages(html, text, files));
    add('Как изображение', 'Вставить снимок из буфера обмена', () =>
      insertImageFiles(files));
    add('Только текст', 'Удалить всё форматирование', () =>
      insertPlainText(text));

    document.body.appendChild(menu);
    pasteOptions = menu;
    const left = rect && rect.width >= 0 ? rect.left : 12;
    const top = rect ? rect.bottom + 6 : 12;
    menu.style.left = Math.max(4, Math.min(left, window.innerWidth - menu.offsetWidth - 4)) + 'px';
    menu.style.top = Math.max(4, Math.min(top, window.innerHeight - menu.offsetHeight - 4)) + 'px';
    formatted.focus();
  }

  try {
    editor = Jodit.make('#editor', {
      language: 'ru',
      height: '100%',
      minHeight: 180,
      toolbarAdaptive: false,
      toolbarSticky: false,
      statusbar: true,
      spellcheck: true,
      askBeforePasteHTML: false,
      askBeforePasteFromWord: false,
      processPasteHTML: true,
      defaultActionOnPaste: 'insert_as_html',
      wrapNodes: { exclude: new Set(['hr', 'style', 'br', 'details']) },
      uploader: { insertImageAsBase64URI: true },
      buttons: [
        'undo', 'redo', '|', 'paragraph', 'outline', 'codeLanguage', 'noteTags', 'font', 'fontsize', 'brush', '|',
        'bold', 'italic', 'underline', 'strikethrough', 'superscript', 'subscript', 'eraser', '|',
        'ul', 'ol', 'outdent', 'indent', 'align', '|',
        'link', 'image', 'table', 'hr', 'symbols', '|',
        'find', 'selectall', 'source', 'fullsize'
      ],
      controls: {
        outline: {
          text: 'Секции',
          tooltip: 'Сворачивание секций заметки',
          list: outlineMenuLabels,
          exec(jodit, current, context) {
            const command = context?.control?.args?.[0];
            if (command) runOutline(command);
            return false;
          }
        },
        codeLanguage: {
          text: 'Код',
          tooltip: 'Вставить блок кода с выбором языка',
          list: {
            csharp: 'C#',
            javascript: 'JavaScript',
            typescript: 'TypeScript',
            json: 'JSON',
            sql: 'SQL',
            xml: 'XML / HTML',
            css: 'CSS',
            python: 'Python',
            powershell: 'PowerShell',
            bash: 'Bash',
            plaintext: 'Обычный текст'
          },
          exec(jodit, current, context) {
            const args = context && context.control && context.control.args;
            insertCodeBlock(args && args.length ? args[0] : 'plaintext');
          }
        },
        noteTags: {
          text: 'Теги',
          tooltip: 'Назначить тег текущей строке',
          exec(jodit) {
            // Нажатие на toolbar переводит фокус с редактора. Не заменяем
            // сохранённую позицию диапазоном самой кнопки.
            rememberNoteTagRange();
            const container = jodit.container.querySelector(
              '.jodit-toolbar-button_noteTags, .jodit-toolbar-button_notetags');
            noteTagButton = container
              ? (container.querySelector('button') || container) : null;
            if (noteTagMenu) closeNoteTagMenu(); else showNoteTagMenu();
            return false;
          }
        },
        source: { tooltip: 'Исходный HTML' }
      }
    });

    const status = document.querySelector('#status');
    if (status) status.remove();
    const editable = editor.editor;
    editor.events.on('afterFindAndSelect', () => {
      const target = outlineElement(window.getSelection()?.anchorNode);
      if (target && window.docsetsRevealOutline(target)) target.scrollIntoView({ block: 'nearest' });
    });
    editable.addEventListener('click', event => {
      const summary = event.target.closest('summary');
      const section = summary?.parentElement;
      if (!section?.matches(outlineSelector)) return;
      event.preventDefault();
      const box = summary.getBoundingClientRect();
      const indicator = getComputedStyle(summary).direction === 'rtl'
        ? box.right - event.clientX : event.clientX - box.left;
      if (event.detail !== 0 && (indicator < 0 || indicator > 22)) return;
      const id = section.dataset.docsetsSection;
      if (!foldedSections.delete(id)) foldedSections.add(id);
      updateOutlineState();
    }, true);
    document.addEventListener('keydown', event => {
      if (event.key === 'Control' && editable.contains(event.target))
        startNoteCodeLookup(editable);
    }, true);
    document.addEventListener('keyup', event => {
      if (event.key === 'Control') clearNoteCode();
    }, true);
    window.addEventListener('blur', clearNoteCode);
    editable.addEventListener('click', event => {
      if (!event.ctrlKey || event.button !== 0) return;
      const excluded = event.target.closest('a, [contenteditable="false"]');
      if (excluded && excluded !== editable && editable.contains(excluded)) return;
      if (!noteCodeActive) startNoteCodeLookup(editable);
      const match = noteCodeRanges.find(entry => Array.from(entry.range.getClientRects()).some(rect =>
        event.clientX >= rect.left && event.clientX < rect.right &&
        event.clientY >= rect.top && event.clientY < rect.bottom));
      if (!match) return;
      event.preventDefault();
      event.stopImmediatePropagation();
      clearNoteCode();
      send({ type: 'noteCodeClick', name: match.name });
    }, true);
    editable.tabIndex = 0;
    noteTagButton = editor.container.querySelector(
      '.jodit-toolbar-button_noteTags button, .jodit-toolbar-button_notetags button');
    if (noteTagButton) noteTagButton.disabled = !noteTagStyles.length;
    document.addEventListener('pointerdown', event => {
      const button = event.target && event.target.closest
        ? event.target.closest('.jodit-toolbar-button_noteTags button, ' +
          '.jodit-toolbar-button_notetags button') : null;
      if (button) rememberNoteTagRange();
    }, true);
    document.addEventListener('selectionchange', () => rememberNoteTagRange());
    editable.addEventListener('mousedown', () => {
      lastPastedPlainText = null;
      scheduleSyntaxHighlight();
    }, true);
    editable.addEventListener('focusin', () => scheduleSyntaxHighlight(), true);
    editable.addEventListener('click', () => scheduleSyntaxHighlight(), true);
    editable.addEventListener('click', event => {
      const icon = event.target && event.target.closest
        ? event.target.closest('.docsets-note-tag-icon') : null;
      const tag = icon && icon.parentElement && icon.parentElement.classList.contains('docsets-note-tag')
        ? icon.parentElement : null;
      if (!tag) return;
      const behavior = (tag.getAttribute('data-docsets-tag-behavior') || 'marker').toLowerCase();
      if (behavior !== 'checkbox' && behavior !== 'toggle') return;
      if ((tag.getAttribute('data-docsets-tag-state') || '').toLowerCase() === 'disabled') return;
      event.preventDefault();
      event.stopPropagation();
      const completed = (tag.getAttribute('data-docsets-tag-state') || '').toLowerCase() === 'completed';
      tag.setAttribute('data-docsets-tag-state', completed ? 'active' : 'completed');
      if (behavior === 'checkbox') {
        if (completed) tag.removeAttribute('data-docsets-note-tag-completed-at');
        else tag.setAttribute('data-docsets-note-tag-completed-at', new Date().toISOString());
      }
      refreshNoteTagIcon(tag);
      editor.synchronizeValues();
      editor.events.fire('change', editor.value);
    }, true);
    editable.addEventListener('input', () => scheduleSyntaxHighlight(30), true);
    editable.addEventListener('compositionend', () => scheduleSyntaxHighlight(30), true);
    editable.addEventListener('beforeinput', event => {
      if (event.inputType !== 'insertFromPaste') {
        lastPastedPlainText = null;
      }
    }, true);

    // Некоторые команды Jodit заменяют текстовые узлы без немедленного события
    // change. Старые CSS Range после этого недействительны, поэтому наблюдаем
    // непосредственно за DOM редактора. Сама подсветка DOM не изменяет и цикла
    // MutationObserver не создаёт.
    const syntaxObserver = new MutationObserver(mutations => {
      if (mutations.some(mutation =>
        mutation.type === 'characterData' ||
        mutation.type === 'childList' ||
        (mutation.type === 'attributes' &&
          (mutation.attributeName === 'class' || mutation.attributeName === 'data-language'))))
        scheduleSyntaxHighlight(30);
    });
    syntaxObserver.observe(editable, {
      subtree: true,
      childList: true,
      characterData: true,
      attributes: true,
      attributeFilter: ['class', 'data-language']
    });

    editor.events.on('change', () => {
      scheduleSyntaxHighlight(30);
      if (suppressChanges) return;
      document.querySelectorAll('.jodit-wysiwyg .docsets-metafile').forEach(item => {
        const image = item.querySelector(':scope > img');
        if (!image) return;
        const width = Math.max(1, Math.round(image.getBoundingClientRect().width || image.width || 1));
        const height = Math.max(1, Math.round(image.getBoundingClientRect().height || image.height || 1));
        item.setAttribute('data-docsets-width', String(width));
        item.setAttribute('data-docsets-height', String(height));
        image.setAttribute('width', String(width));
        image.setAttribute('height', String(height));
      });
      scheduleMetafileChecks(250);
      // Передаём актуальный снимок вместе с признаком изменения. При закрытии
      // Visual Studio нельзя синхронно запрашивать DOM WebView2: это приводит
      // к взаимной блокировке потока UI и процесса браузера.
      send({ type: 'changed', html: currentHtml() });
      scheduleContentUpdate();
    });
    editor.events.on('blur', () => {
      send({ type: 'content', html: currentHtml() });
      send({ type: 'editingCompleted' });
    });

    editable.addEventListener('keydown', event => {
      if (handleOutlineKey(event)) {
        event.preventDefault();
        event.stopImmediatePropagation();
        return;
      }
      const selection = window.getSelection();
      if (event.key === 'Tab' && !event.ctrlKey && !event.metaKey && !event.altKey &&
          changeLineIndent(selection, event.shiftKey)) {
        event.preventDefault();
        event.stopImmediatePropagation();
        return;
      }
      const range = selection && selection.rangeCount ? selection.getRangeAt(0).cloneRange() : null;
      if (event.key === 'Backspace' && range?.collapsed && !event.ctrlKey &&
          !event.metaKey && !event.altKey && !event.shiftKey &&
          changeLineIndent(selection, true, false)) {
        event.preventDefault();
        event.stopImmediatePropagation();
        return;
      }
      if (event.key === 'Backspace' && removeNoteTagAtCaret(range)) {
        event.preventDefault();
        event.stopImmediatePropagation();
        return;
      }
      const shortcut = (event.ctrlKey || event.metaKey) && !event.altKey && !event.shiftKey &&
        /^[1-9]$/.test(event.key || '') ? Number(event.key) - 1 : -1;
      if (shortcut >= 0 && shortcut < noteTagStyles.length) {
        event.preventDefault();
        event.stopImmediatePropagation();
        setNoteTagForRange(noteTagStyles[shortcut].id, range);
        return;
      }
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 's') {
        event.preventDefault();
        send({ type: 'content', html: currentHtml() });
        send({ type: 'save' });
      }
    }, true);
    document.addEventListener('keydown', event => {
      const key = String(event.key || '').toLowerCase();
      const undo = ((event.ctrlKey || event.metaKey) && !event.shiftKey && key === 'z') ||
        (event.altKey && !event.ctrlKey && !event.metaKey && key === 'backspace');
      if (!undo) return;
      event.preventDefault();
      event.stopPropagation();
      event.stopImmediatePropagation();
      editor.execCommand('undo');
    }, true);
    editable.addEventListener('paste', event => {
      if (!event.clipboardData) return;
      const html = event.clipboardData.getData('text/html') || '';
      const text = event.clipboardData.getData('text/plain') || '';
      const files = Array.from(event.clipboardData.files || []).filter(Boolean);
      if (files.some(file => !imageMime(file))) {
        event.preventDefault();
        event.stopImmediatePropagation();
        insertDroppedFiles(files);
        return;
      }
      const images = files;
      if (html && images.length) {
        event.preventDefault();
        event.stopImmediatePropagation();
        showPasteOptions(html, text, images);
        return;
      }
      // Семантический HTML имеет приоритет над параллельным снимком OneNote.
      // Если HTML отсутствует, изображение проходит через asset-хранилище.
      event.preventDefault();
      event.stopImmediatePropagation();
      if (html) insertFormattedHtml(html, text);
      else if (images.length) insertImageFiles(images);
      else if (text) {
        if (!insertPastedUrl(text)) insertPlainText(text);
      }
      else send({ type: 'fileClipboard' });
    }, true);
    editable.addEventListener('dragover', event => {
      if (!Array.from(event.dataTransfer?.types || []).includes('Files')) return;
      event.preventDefault();
      event.stopImmediatePropagation();
      event.dataTransfer.dropEffect = 'copy';
    }, true);
    editable.addEventListener('drop', event => {
      if (!event.dataTransfer?.files?.length) return;
      const range = event.clientX >= 0 && event.clientY >= 0
        ? document.caretRangeFromPoint(event.clientX, event.clientY) : null;
      if (range && editable.contains(range.startContainer)) restoreRange(range);
      if (!insertDroppedFiles(event.dataTransfer.files)) return;
      event.preventDefault();
      event.stopImmediatePropagation();
    }, true);
    editable.addEventListener('copy', event => {
      const selection = window.getSelection();
      if (!selection || !selection.rangeCount) return;
      const range = selection.getRangeAt(0);
      const startCode = closestCode(range.startContainer);
      const endCode = closestCode(range.endContainer);
      if (startCode && startCode === endCode && !range.collapsed) {
        event.preventDefault();
        event.stopImmediatePropagation();
        const text = selection.toString();
        send({
          type: 'copyContent',
          html: buildCodeClipboardHtml(text, codeLanguage(startCode)),
          text
        });
        return;
      }
      const text = indentedSelectionText(range, editable);
      const html = selectionClipboardHtml(range);
      if (text === null && !/<img\b/i.test(html) &&
          !/margin-left\s*:/i.test(html)) return;
      event.preventDefault();
      event.stopImmediatePropagation();
      send({ type: 'copyContent', html, text: text ?? selection.toString() });
    }, true);
    document.addEventListener('click', event => {
      if (pasteOptions && !pasteOptions.contains(event.target)) closePasteOptions();
      if (noteTagMenu && !noteTagMenu.contains(event.target) && event.target !== noteTagButton)
        closeNoteTagMenu();
      const target = event.target && event.target.nodeType === Node.TEXT_NODE
        ? event.target.parentElement
        : event.target;
      const anchor = target && target.closest ? target.closest('.jodit-wysiwyg a[href]') : null;
      if (!anchor) return;
      event.preventDefault();
      event.stopPropagation();
      event.stopImmediatePropagation();
      const bookmark = anchor.getAttribute('data-docsets-code-bookmark') || '';
      const link = {
        type: 'link',
        target: fromEditorLink(anchor.getAttribute('href') || anchor.href)
      };
      if (bookmark) link.bookmark = bookmark;
      send(link);
    }, true);
    editable.addEventListener('dblclick', event => {
      const attachment = event.target && event.target.closest
        ? event.target.closest('[data-docsets-attachment]') : null;
      if (!attachment) return;
      event.preventDefault();
      event.stopImmediatePropagation();
      send({ type: 'attachment', action: 'open',
        target: attachment.getAttribute('data-docsets-attachment') || '' });
    }, true);
    let contextLink = null;
    let editingLink = null;
    document.addEventListener('contextmenu', event => {
      contextOutlineRange = null;
      if (!editable.contains(event.target) || !editable.isContentEditable) return;
      const selection = outlineSelection();
      const point = event.button === 2 && (!selection || selection.collapsed)
        ? document.caretRangeFromPoint(event.clientX, event.clientY) : null;
      contextOutlineRange = point && editable.contains(point.startContainer) ? point : selection;
    }, true);
    editable.addEventListener('contextmenu', event => {
      contextLink = event.target.closest('a[href]');
      const attachment = event.target && event.target.closest
        ? event.target.closest('[data-docsets-attachment]') : null;
      if (!attachment) return;
      event.preventDefault();
      event.stopImmediatePropagation();
      closePasteOptions();
      const menu = document.createElement('div');
      menu.className = 'docsets-paste-options';
      const button = document.createElement('button');
      button.type = 'button';
      button.textContent = 'Открыть с помощью...';
      button.addEventListener('click', click => {
        click.preventDefault();
        click.stopPropagation();
        closePasteOptions();
        send({ type: 'attachment', action: 'openWith',
          target: attachment.getAttribute('data-docsets-attachment') || '' });
      });
      menu.appendChild(button);
      document.body.appendChild(menu);
      pasteOptions = menu;
      menu.style.left = Math.max(4, Math.min(event.clientX,
        window.innerWidth - menu.offsetWidth - 4)) + 'px';
      menu.style.top = Math.max(4, Math.min(event.clientY,
        window.innerHeight - menu.offsetHeight - 4)) + 'px';
      button.focus();
    }, true);

    window.docsetsReadContextLink = () => {
      if (!editable.isContentEditable || !editable.contains(contextLink)) return null;
      editingLink = contextLink;
      return {
        href: editingLink.getAttribute('href'),
        target: fromEditorLink(editingLink.getAttribute('href')),
        caption: editingLink.innerText,
        bookmark: editingLink.getAttribute('data-docsets-code-bookmark')
      };
    };

    window.docsetsUpdateContextLink = (originalHref, href, caption, bookmark) => {
      const anchor = editingLink;
      editingLink = null;
      if (!editable.isContentEditable || !editable.contains(anchor) ||
          anchor.getAttribute('href') !== originalHref) return false;
      editor.history.updateStack();
      const label = String(caption ?? '').replace(/\r\n?/g, '\n');
      if (anchor.innerText !== label) {
        if (anchor.closest('pre')) anchor.textContent = label;
        else anchor.replaceChildren(...label.split('\n').flatMap((line, index) =>
          index ? [document.createElement('br'), document.createTextNode(line)] : [document.createTextNode(line)]));
      }
      if (href === null) {
        anchor.replaceWith(...anchor.childNodes);
      } else {
        anchor.setAttribute('href', href);
        if (bookmark) anchor.setAttribute('data-docsets-code-bookmark', bookmark);
        else {
          anchor.removeAttribute('data-docsets-code-bookmark');
          anchor.classList.remove('docsets-code-bookmark');
        }
      }
      editor.synchronizeValues();
      editor.history.updateStack();
      return true;
    };

    send({
      type: 'ready',
      readOnly: !!editor.options.readonly,
      contentEditable: editable.isContentEditable
    });
  } catch (error) {
    const status = document.querySelector('#status');
    if (status) status.textContent = 'Jodit недоступен: ' + (error && error.message ? error.message : error);
    send({ type: 'error', message: String(error && error.stack ? error.stack : error) });
  }

  window.docsetsSetHtml = html => {
    if (!editor) return false;
    contextOutlineRange = null;
    clearNoteCode();
    lastPastedPlainText = null;
    suppressChanges = true;
    try {
      editor.value = toEditorHtml(html || '');
      editor.history.clear();
      scheduleSyntaxHighlight();
      scheduleMetafileChecks(0);
    }
    finally { suppressChanges = false; }
    return true;
  };

  window.docsetsGetHtml = () => currentHtml();

  window.docsetsSetNoteTagStyles = styles => {
    noteTagStyles = Array.isArray(styles) ? styles.filter(style => style && style.id) : [];
    if (noteTagButton) noteTagButton.disabled = !noteTagStyles.length;
    closeNoteTagMenu();
    return noteTagStyles.length;
  };

  window.docsetsExportSession = () => {
    if (!editor || !editor.history || !editor.history.__stack) return null;
    const history = editor.history;
    // После Undo в стеке уже существует ветка Redo. updateStack() сравнивает также
    // выделение и при малейшем отличии создаёт новую команду, очищая эту ветку.
    // Незавершённое текущее изменение фиксируем только на вершине истории.
    if (!history.canRedo()) history.updateStack();
    const stack = history.__stack;
    const clone = value => value == null ? null : JSON.parse(JSON.stringify(value));
    return {
      version: 1,
      html: currentHtml(),
      current: clone(history.snapshot.make()),
      startValue: clone(history.startValue),
      updateTick: history.updateTick || 0,
      stackPosition: stack.stackPosition,
      commands: (stack.commands || []).map(command => ({
        oldValue: clone(command.oldValue),
        newValue: clone(command.newValue),
        tick: command.tick || 0
      }))
    };
  };

  window.docsetsRestoreSession = (session, expectedHtml) => {
    if (!editor) return false;
    contextOutlineRange = null;
    lastPastedPlainText = null;
    const expected = String(expectedHtml || '');
    if (!session || session.version !== 1 || String(session.html || '') !== expected ||
        !session.current || !Array.isArray(session.commands)) {
      window.docsetsSetHtml(expected);
      return false;
    }

    suppressChanges = true;
    try {
      const history = editor.history;
      const stack = history.__stack;
      history.snapshot.restore(session.current);
      stack.commands = session.commands.map(command => ({
        oldValue: command.oldValue,
        newValue: command.newValue,
        tick: command.tick || 0,
        undo() { history.snapshot.restore(this.oldValue); },
        redo() { history.snapshot.restore(this.newValue); }
      }));
      stack.stackPosition = Math.max(-1,
        Math.min(Number(session.stackPosition) || 0, stack.commands.length - 1));
      history.startValue = session.startValue || session.current;
      history.updateTick = Number(session.updateTick) || 0;
      history.fireChangeStack();
      editor.synchronizeValues();
      scheduleSyntaxHighlight();
      scheduleMetafileChecks(0);
    } finally {
      suppressChanges = false;
    }
    return true;
  };

  window.docsetsTestHistoryCommand = command => {
    if (!editor) return false;
    if (String(command || '').toLowerCase() === 'redo') editor.history.redo();
    else editor.history.undo();
    editor.synchronizeValues();
    return true;
  };

  window.docsetsFocusEditor = () => {
    if (!editor) return false;
    editor.focus();
    return true;
  };

  window.docsetsSetToolbarVisible = visible => {
    if (!editor || !editor.container) return false;
    editor.container.classList.toggle('docsets-toolbar-hidden', !visible);
    try { editor.events.fire('resize'); } catch (_) { }
    return true;
  };

  window.docsetsIsToolbarVisible = () =>
    !!editor && !!editor.container &&
    !editor.container.classList.contains('docsets-toolbar-hidden');

  window.docsetsExecCommand = command => {
    if (!editor) return false;
    const normalized = String(command || '').toLowerCase();
    if (normalized === 'copy' || normalized === 'cut' || normalized === 'paste')
      return document.execCommand(normalized);
    if (normalized === 'selectall') {
      editor.execCommand('selectall');
      return true;
    }
    if (normalized === 'find') {
      editor.execCommand('find');
      return true;
    }
    editor.execCommand(normalized);
    return true;
  };

  window.docsetsHighlightSearch = (value, occurrence) => {
    value = String(value || '');
    occurrence = Math.max(0, Number(occurrence) || 0);
    if (!value) return false;
    const root = document.querySelector('.jodit-wysiwyg');
    if (!root) return false;
    const needle = value.toLocaleLowerCase();
    const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    let node;
    let count = 0;
    while ((node = walker.nextNode())) {
      const text = String(node.nodeValue || '');
      const haystack = text.toLocaleLowerCase();
      let offset = 0;
      let index;
      while ((index = haystack.indexOf(needle, offset)) >= 0) {
        if (count++ === occurrence) {
          window.docsetsRevealOutline(node.parentElement);
          const range = document.createRange();
          range.setStart(node, index);
          range.setEnd(node, index + value.length);
          const selection = window.getSelection();
          selection.removeAllRanges();
          selection.addRange(range);
          if (node.parentElement) node.parentElement.scrollIntoView({
            block: 'center',
            inline: 'nearest'
          });
          editor.focus();
          return true;
        }
        offset = index + Math.max(1, needle.length);
      }
    }
    return false;
  };

  window.docsetsInsertCodeBlock = (language, source) =>
    insertCodeBlock(language, source);

  window.docsetsApplySyntaxHighlight = () => applySyntaxHighlights();

  window.docsetsBuildCodeClipboardHtml = (source, language) =>
    buildCodeClipboardHtml(source, language);

  window.docsetsCompleteImage = (requestId, assetUrl) => {
    const marker = document.querySelector('[data-docsets-image-request="' + requestId + '"]');
    if (!marker) return false;
    if (marker.nodeName === 'IMG') {
      marker.src = assetUrl;
      marker.removeAttribute('data-docsets-image-request');
      marker.removeAttribute('data-docsets-original-src');
    } else {
      const image = document.createElement('img');
      image.src = assetUrl;
      image.alt = 'image';
      marker.replaceWith(image);
    }
    editor.synchronizeValues();
    editor.events.fire('change', editor.value);
    return true;
  };

  window.docsetsReserveClipboardFiles = names => {
    if (!editor || !editor.editor.isContentEditable) return [];
    return names.map(name => {
      const mime = imageMime({ name });
      if (!mime) return { id: reserveAttachment(name), mime };
      const id = 'jodit-image-' + (++requestNumber);
      editor.s.insertHTML('<span class="docsets-image-pending" contenteditable="false" ' +
        'data-docsets-image-request="' + id + '">Изображение…</span>');
      return { id, mime };
    });
  };

  window.docsetsCompleteFileAttachment = (id, html) => {
    const marker = document.querySelector('[data-docsets-file-request="' + id + '"]');
    if (!marker) return false;
    const template = document.createElement('template');
    template.innerHTML = toEditorHtml(html);
    marker.replaceWith(template.content);
    editor.synchronizeValues();
    editor.events.fire('change', editor.value);
    return true;
  };

  window.docsetsFailFileAttachment = (id, message) => {
    const marker = document.querySelector('[data-docsets-file-request="' + id + '"]');
    if (!marker) return false;
    marker.textContent = message;
    return true;
  };

  window.docsetsInsertMetafile = html => {
    if (!editor || !html) return false;
    const template = document.createElement('template');
    template.innerHTML = html;
    template.content.querySelectorAll('img[src]').forEach(image => {
      const source = image.getAttribute('src') || '';
      if (source.toLowerCase().startsWith('asset:'))
        image.setAttribute('src', ASSET_PREFIX + source.substring(6).replace(/^\/+/, ''));
    });
    editor.s.insertHTML(template.innerHTML);
    editor.events.fire('change');
    return true;
  };

  window.docsetsCompleteMetafilePreview = (assetId, previewReference, previewUrl,
      width, height, rendererVersion) => {
    if (!editor || !assetId) return false;
    let updated = false;
    editor.editor.querySelectorAll('.docsets-metafile').forEach(item => {
      if ((item.getAttribute('data-docsets-asset-id') || '') !== assetId) return;
      const itemWidth = Math.max(1, Number(item.getAttribute('data-docsets-width')) || 1);
      const itemHeight = Math.max(1, Number(item.getAttribute('data-docsets-height')) || 1);
      if (Math.round(itemWidth) !== Math.round(width) || Math.round(itemHeight) !== Math.round(height)) return;
      let image = item.querySelector(':scope > img');
      if (!image) { image = document.createElement('img'); item.appendChild(image); }
      item.setAttribute('data-docsets-preview-src', previewReference || '');
      item.setAttribute('data-docsets-renderer-version', String(rendererVersion || 0));
      image.setAttribute('src', previewUrl || previewReference || '');
      image.setAttribute('width', String(width));
      image.setAttribute('height', String(height));
      image.setAttribute('draggable', 'false');
      item.classList.remove('docsets-metafile-placeholder');
      updated = true;
    });
    pendingMetafilePreviews.delete(assetId + '|' + width + 'x' + height + '|v' + rendererVersion);
    if (updated) {
      editor.synchronizeValues();
      editor.events.fire('change', editor.value);
    }
    return updated;
  };

  window.docsetsFailMetafilePreview = (assetId, width, height, rendererVersion) => {
    pendingMetafilePreviews.delete(assetId + '|' + width + 'x' + height + '|v' + rendererVersion);
    editor && editor.editor.querySelectorAll('.docsets-metafile').forEach(item => {
      if ((item.getAttribute('data-docsets-asset-id') || '') === assetId)
        item.classList.add('docsets-metafile-placeholder');
    });
    return true;
  };

  window.docsetsFailImage = (requestId, message) => {
    const marker = document.querySelector('[data-docsets-image-request="' + requestId + '"]');
    if (!marker) return false;
    if (marker.nodeName === 'IMG') {
      const originalSource = marker.getAttribute('data-docsets-original-src') || '';
      if (originalSource) marker.src = originalSource;
      marker.removeAttribute('data-docsets-image-request');
      marker.removeAttribute('data-docsets-original-src');
      return true;
    }
    marker.textContent = message || 'Не удалось сохранить изображение';
    marker.removeAttribute('data-docsets-image-request');
    return true;
  };

  function insertLinkWithHistory(html) {
    const history = editor.history;
    const before = history.snapshot.make();
    if (history.startValue.html !== before.html) history.updateStack();
    else history.startValue = before;

    history.snapshot.transaction(() => {
      editor.s.insertHTML(html);
      editor.focus();
    });
    history.updateStack();
    return true;
  }

  window.docsetsInsertResolvedLink = link => {
    if (!editor || !link) return false;
    const caption = link.caption || link.target || 'Ссылка';
    const href = link.href || link.target || '';
    const selection = window.getSelection();
    let before = '';
    let after = '';
    if (selection && selection.rangeCount) {
      const range = selection.getRangeAt(0);
      if (range.startContainer.nodeType === Node.TEXT_NODE)
        before = range.startContainer.data.charAt(Math.max(0, range.startOffset - 1));
      if (range.endContainer.nodeType === Node.TEXT_NODE)
        after = range.endContainer.data.charAt(range.endOffset);
    }
    const prefix = before && !/\s/.test(before) ? ' ' : '';
    const suffix = after && !/\s/.test(after) ? ' ' : '';
    return insertLinkWithHistory(prefix + '<a href="' + escapeHtml(href) + '">' +
      escapeHtml(caption) + '</a>' + suffix);
  };

    window.docsetsInsertEmbeddedBookmarkLink = link => {
        if (!editor || !link || !link.bookmark) return false;

        const escape = value => String(value || '').replace(/[&<>"']/g, char =>
            ({
                '&': '&amp;',
                '<': '&lt;',
                '>': '&gt;',
                '"': '&quot;',
                "'": '&#39;'
            })[char]);

        const decodeBookmark = value => {
            let base64 = String(value || '')
                .replace(/-/g, '+')
                .replace(/_/g, '/');

            while (base64.length % 4)
                base64 += '=';

            const bytes = Uint8Array.from(
                atob(base64),
                character => character.charCodeAt(0));

            return JSON.parse(new TextDecoder('utf-8').decode(bytes));
        };

        let bookmark;

        try {
            bookmark = decodeBookmark(link.bookmark);
        } catch (error) {
            console.error('Не удалось декодировать DocSets bookmark.', error);
            return false;
        }

        const href = link.href || '';
        const methodName = bookmark.s || 'Ссылка';
        const selectedCode =
            bookmark.e && typeof bookmark.e.x === 'string'
                ? bookmark.e.x
                : '';

        const language = 'csharp';

        const html =
            '<pre class="docsets-code-block" data-language="' +
            escape(language) + '">' +
            '<code class="language-' + escape(language) + '">' +
            '<a href="' + escape(href) + '"' +
            ' class="docsets-code-bookmark"' +
            ' data-docsets-code-bookmark="' + escape(link.bookmark) + '"' +
            ' style="white-space:pre-wrap">' +
            escape(methodName) +
            '</a>\n' +
            escape(selectedCode) +
            '</code>' +
            '</pre>' +
            '<p><br></p>';

        return insertLinkWithHistory(html);
    };

    window.docsetsInsertEmbeddedBookmarkLink1 = link => {
        if (!editor || !link || !link.bookmark) return false;
        const caption = link.caption || 'Ссылка';
        const href = link.href || '';
        const selection = window.getSelection();
        let before = '';
        let after = '';
        if (selection && selection.rangeCount) {
            const range = selection.getRangeAt(0);
            if (range.startContainer.nodeType === Node.TEXT_NODE)
                before = range.startContainer.data.charAt(Math.max(0, range.startOffset - 1));
            if (range.endContainer.nodeType === Node.TEXT_NODE)
                after = range.endContainer.data.charAt(range.endOffset);
        }
        const prefix = before && !/\s/.test(before) ? ' ' : '';
        const suffix = after && !/\s/.test(after) ? ' ' : '';
        const escape = value => String(value || '').replace(/[&<>"']/g, char =>
            ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[char]);
        editor.s.insertHTML(prefix + '<a href="' + escape(href) +
            '" class="docsets-code-bookmark" data-docsets-code-bookmark="' +
            escape(link.bookmark) + '" style="white-space:pre-wrap">' +
            escape(caption) + '</a>' + suffix);
        editor.focus();
        return true;
    };

  window.docsetsCreateAnchor = () => {
    if (!editor) return null;
    const selection = window.getSelection();
    if (!selection || selection.rangeCount !== 1) return null;
    const range = selection.getRangeAt(0);
    if (!editor.editor.contains(range.commonAncestorContainer)) return null;
    const id = 'docsets-anchor-' + (self.crypto && crypto.randomUUID
      ? crypto.randomUUID()
      : Date.now().toString(36) + '-' + Math.random().toString(36).slice(2));
    const text = selection.toString();
    const marker = (attribute, value) => {
      const span = document.createElement('span');
      span.setAttribute(attribute, value);
      span.setAttribute('aria-hidden', 'true');
      span.style.cssText = 'display:inline-block;width:0;overflow:hidden;line-height:0';
      span.textContent = '\u200b';
      return span;
    };
    const endRange = range.cloneRange();
    endRange.collapse(false);
    endRange.insertNode(marker('data-docsets-anchor-end', id));
    const startRange = range.cloneRange();
    startRange.collapse(true);
    const start = marker('data-docsets-anchor-start', id);
    start.id = id;
    startRange.insertNode(start);
    editor.synchronizeValues();
    editor.events.fire('change', editor.value);
    return { id, text };
  };

  window.docsetsSetTestSelection = (offset, length) => {
    if (!editor) return false;
    const walker = document.createTreeWalker(editor.editor, NodeFilter.SHOW_TEXT);
    let remaining = Math.max(0, offset || 0);
    let startNode = null;
    let startOffset = 0;
    let endRemaining = remaining + Math.max(0, length || 0);
    let endNode = null;
    let endOffset = 0;
    let node;
    while ((node = walker.nextNode())) {
      if (node.parentElement && node.parentElement.closest('.docsets-note-tag-icon')) continue;
      if (!startNode && remaining <= node.data.length) {
        startNode = node;
        startOffset = remaining;
      }
      if (endRemaining <= node.data.length) {
        endNode = node;
        endOffset = endRemaining;
      }
      if (startNode && endNode) {
        const range = document.createRange();
        range.setStart(startNode, startOffset);
        range.setEnd(endNode, endOffset);
        const selection = window.getSelection();
        selection.removeAllRanges();
        selection.addRange(range);
        editor.focus();
        noteTagSavedRange = range.cloneRange();
        return true;
      }
      remaining -= node.data.length;
      endRemaining -= node.data.length;
    }
    return false;
  };

  window.docsetsTestInsertImage = (base64, mime, name) => {
    if (!editor) return false;
    const binary = atob(base64 || '');
    const bytes = new Uint8Array(binary.length);
    for (let index = 0; index < binary.length; index++) bytes[index] = binary.charCodeAt(index);
    return insertImageFiles([
      new File([bytes], name || 'test.png', { type: mime || 'image/png' })
    ]);
  };

  window.docsetsTestIndentedSelectionText = () => {
    const selection = window.getSelection();
    return selection && selection.rangeCount
      ? indentedSelectionText(selection.getRangeAt(0), editor.editor) : null;
  };

  window.docsetsTestSelectionClipboardHtml = () => {
    const selection = window.getSelection();
    return selection && selection.rangeCount ? selectionClipboardHtml(selection.getRangeAt(0)) : null;
  };

  window.docsetsTestIndentKey = (reverse, undo, backspace) => {
    if (!editor) return false;
    return !editor.editor.dispatchEvent(new KeyboardEvent('keydown', {
      bubbles: true, cancelable: true, key: undo ? 'z' : backspace ? 'Backspace' : 'Tab',
      ctrlKey: !!undo, shiftKey: !!reverse
    }));
  };

  window.docsetsTestOutlineKey = code => {
    const sendKey = value => editor.editor.dispatchEvent(new KeyboardEvent('keydown', {
      bubbles: true, cancelable: true, ctrlKey: true, code: 'Key' + value, key: value.toLowerCase()
    }));
    sendKey('M');
    return !sendKey(code);
  };

  window.docsetsTestFoldedSectionCount = () =>
    Array.from(editor.editor.querySelectorAll(outlineSelector))
      .filter(node => getComputedStyle(node.querySelector(':scope > ' + outlineBody)).display === 'none').length;

  window.docsetsTestNoteCodeKey = pressed => {
    editor.editor.focus();
    return editor.editor.dispatchEvent(new KeyboardEvent(pressed ? 'keydown' : 'keyup', {
      bubbles: true, key: 'Control', ctrlKey: !!pressed
    }));
  };

  window.docsetsTestNoteCodeState = () => ({
    enabled: noteCodeEnabled, active: noteCodeActive,
    names: noteCodeRanges.map(item => item.name),
    highlightSupported: !!(window.Highlight && CSS.highlights),
    editorBounds: editor.editor.getBoundingClientRect(),
    viewport: [window.innerWidth, window.innerHeight]
  });

  window.docsetsTestNoteCodeClick = name => {
    const entry = noteCodeRanges.find(candidate => candidate.name === name);
    if (!entry) return false;
    const rect = entry.range.getBoundingClientRect();
    const accepted = !entry.range.startContainer.parentElement.dispatchEvent(new MouseEvent('click', {
      bubbles: true, cancelable: true, ctrlKey: true,
      clientX: rect.left + rect.width / 2, clientY: rect.top + rect.height / 2
    }));
    return { accepted, rect, state: window.docsetsTestNoteCodeState() };
  };

  window.docsetsTestAttachment = (name, base64, drop) => {
    if (!editor) return false;
    const dataTransfer = new DataTransfer();
    const bytes = Uint8Array.from(atob(base64), character => character.charCodeAt(0));
    dataTransfer.items.add(new File([bytes], name, { type: 'application/octet-stream' }));
    if (!drop) return !editor.editor.dispatchEvent(new ClipboardEvent('paste', {
      bubbles: true, cancelable: true, clipboardData: dataTransfer
    }));
    const options = { bubbles: true, cancelable: true, dataTransfer, clientX: -1000, clientY: -1000 };
    const acceptsDrop = !editor.editor.dispatchEvent(new DragEvent('dragover', options));
    return !editor.editor.dispatchEvent(new DragEvent('drop', options)) && acceptsDrop;
  };

  window.docsetsTestLinkPaste = (html, text) => {
    if (!editor) return false;
    const clipboardData = new DataTransfer();
    if (html) clipboardData.setData('text/html', html);
    clipboardData.setData('text/plain', text);
    return !editor.editor.dispatchEvent(new ClipboardEvent('paste', {
      bubbles: true, cancelable: true, clipboardData
    }));
  };

  window.docsetsTestMixedPaste = (html, text, base64, mime, name, choice) => {
    if (!editor) return false;
    const binary = atob(base64 || '');
    const bytes = new Uint8Array(binary.length);
    for (let index = 0; index < binary.length; index++) bytes[index] = binary.charCodeAt(index);
    const files = [new File([bytes], name || 'clipboard.png', { type: mime || 'image/png' })];
    if (choice === 'image') return insertImageFiles(files);
    if (choice === 'text') { insertPlainText(text); return true; }
    insertFormattedHtmlWithImages(html, text, files);
    return true;
  };

  window.docsetsTestPasteAndCode = (text, language) => {
    if (!editor) return false;
    insertPlainText(text);
    return insertCodeBlock(language);
  };

  window.docsetsTestSelectAllAndCode = language => {
    if (!editor) return false;
    const range = document.createRange();
    range.selectNodeContents(editor.editor);
    const selection = window.getSelection();
    selection.removeAllRanges();
    selection.addRange(range);
    return insertCodeBlock(language);
  };

  window.docsetsTestToggleNoteTag = (styleId, offset, length) => {
    window.docsetsSetTestSelection(offset, length);
    const selection = window.getSelection();
    const range = selection && selection.rangeCount ? selection.getRangeAt(0).cloneRange() : null;
    return setNoteTagForRange(String(styleId || ''), range);
  };

  window.docsetsTestIsNoteTagChecked = (styleId, offset, length) => {
    window.docsetsSetTestSelection(offset, length);
    const selection = window.getSelection();
    const range = selection && selection.rangeCount ? selection.getRangeAt(0).cloneRange() : null;
    const block = currentNoteTagBlock(range);
    return !!block && blockHasNoteTag(block, String(styleId || ''));
  };

  window.docsetsTestBackspaceAtFirstNoteTag = () => {
    const content = editor && editor.editor.querySelector('.docsets-note-tag-content');
    if (!content) return false;
    const range = document.createRange();
    range.selectNodeContents(content);
    range.collapse(true);
    const selection = window.getSelection();
    selection.removeAllRanges();
    selection.addRange(range);
    content.dispatchEvent(new KeyboardEvent('keydown', {
      key: 'Backspace', code: 'Backspace', bubbles: true, cancelable: true
    }));
    return true;
  };

  window.docsetsTestBackspaceAtNestedNoteTag = () => {
    const content = editor && editor.editor.querySelector(
      '.docsets-note-tag .docsets-note-tag .docsets-note-tag-content');
    if (!content) return false;
    const range = document.createRange();
    range.selectNodeContents(content);
    range.collapse(true);
    const selection = window.getSelection();
    selection.removeAllRanges();
    selection.addRange(range);
    content.dispatchEvent(new KeyboardEvent('keydown', {
      key: 'Backspace', code: 'Backspace', bubbles: true, cancelable: true
    }));
    return true;
  };

  window.docsetsTestOpenNoteTagsMenu = (offset, length) => {
    if (!window.docsetsSetTestSelection(offset, length) || !noteTagButton) return false;
    noteTagButton.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, cancelable: true }));
    noteTagButton.click();
    return !!noteTagMenu;
  };

  window.docsetsTestMenuStyleChecked = styleId => {
    if (!noteTagMenu) return false;
    const index = noteTagStyles.findIndex(style => style.id === String(styleId || ''));
    const checkbox = index >= 0 ? noteTagMenu.querySelectorAll('input[type=checkbox]')[index] : null;
    return !!checkbox && checkbox.checked;
  };

  window.docsetsTestClickMenuStyle = styleId => {
    if (!noteTagMenu) return false;
    const index = noteTagStyles.findIndex(style => style.id === String(styleId || ''));
    const label = index >= 0 ? noteTagMenu.querySelectorAll('label')[index] : null;
    if (!label) return false;
    label.click();
    return true;
  };

  window.docsetsTestCaretInsideRemainingNoteTag = () => {
    const range = editorRange();
    if (!range) return false;
    const element = range.startContainer.nodeType === Node.ELEMENT_NODE
      ? range.startContainer : range.startContainer.parentElement;
    return !!(element && element.closest('.docsets-note-tag-content'));
  };
})();
