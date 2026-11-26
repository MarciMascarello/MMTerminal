// Bridge between xterm.js and the WPF host. Message format is documented in TerminalView.cs.
(() => {
  'use strict';

  const host = window.chrome.webview;
  const send = (msg) => host.postMessage(msg);
  const container = document.getElementById('term');

  let term = null;
  let fit = null;
  let highlighter = null;
  let fitPending = false;
  let pastingLocally = false;

  /** Light/dark or accent changed in the app: recolor the terminal and the syntax highlighting. */
  function applyTheme(theme) {
    if (!term) return;
    document.body.style.background = theme.background;
    term.options.theme = theme;
    if (highlighter) highlighter.setTheme(theme);
  }

  /** Font picker in the app: new family/size for this terminal. */
  function applyFont(font) {
    if (!term) return;
    defaultFontSize = font.defaultFontSize || defaultFontSize;
    term.options.fontFamily = font.fontFamily;
    term.options.fontSize = font.fontSize;
    fitNow();
  }

  /** "Paste for all": each terminal pastes on its own (own bracketed-paste mode), without being mirrored again. */
  function pasteLocal(text) {
    if (!term) return;
    pastingLocally = true;
    try { term.paste(text); } finally { pastingLocally = false; }
  }

  host.addEventListener('message', (e) => {
    const msg = e.data;
    const body = msg.substring(1);
    switch (msg[0]) {
      case 'C': init(JSON.parse(body)); break;
      case 'o': if (term) term.write(body); break;
      case 'p': if (term) term.paste(body); break;
      case 'P': pasteLocal(body); break;
      case 'f': if (term) { scheduleFit(); term.focus(); } break;
      case 'h': if (highlighter) highlighter.setEnabled(body === '1'); break;
      case 'T': applyTheme(JSON.parse(body)); break;
      case 'A': applyFont(JSON.parse(body)); break;
    }
  });

  function init(cfg) {
    if (term) return;
    document.body.style.background = cfg.theme.background;
    defaultFontSize = cfg.defaultFontSize || defaultFontSize;

    term = new Terminal({
      fontFamily: cfg.fontFamily,
      fontSize: cfg.fontSize,
      scrollback: cfg.scrollback,
      theme: cfg.theme,
      windowsPty: cfg.windowsPty || undefined,
      cursorBlink: true,
      allowProposedApi: true,
      drawBoldTextInBrightColors: true,
      smoothScrollDuration: 0,
    });

    fit = new FitAddon.FitAddon();
    term.loadAddon(fit);
    term.loadAddon(new Unicode11Addon.Unicode11Addon());
    term.unicode.activeVersion = '11';

    term.open(container);

    // GPU renderer; falls back to the DOM renderer if WebGL is unavailable or the context is lost.
    try {
      const webgl = new WebglAddon.WebglAddon();
      webgl.onContextLoss(() => webgl.dispose());
      term.loadAddon(webgl);
    } catch (err) {
      console.warn('WebGL indisponível, usando renderizador DOM', err);
    }

    highlighter = window.MMHighlighter(term, cfg.theme);
    highlighter.setEnabled(cfg.highlighting !== false);

    // 'i' = typed here (MultiExec may mirror it to other terminals); 'I' = only for this terminal.
    term.onData((d) => {
      // Replies xterm.js sends by itself are not typing: they go to this terminal only, never mirrored, and
      // must not count as the user picking this terminal (ConPTY turns focus reports on, so losing focus to
      // another panel would send ESC[O and pull the user right back here).
      if (TERMINAL_REPLY.test(d)) {
        send('I' + d);
        return;
      }
      highlighter.noteInput();
      send((pastingLocally ? 'I' : 'i') + d);
    });
    term.onResize(({ cols, rows }) => send('r' + cols + ',' + rows));
    term.onTitleChange((t) => send('t' + t));
    // 'F' = the user picked this terminal (click). Not on plain focus: a window coming back to the front
    // hands focus back to its last terminal, which is not the user choosing it.
    container.addEventListener('mousedown', () => send('F'), { capture: true });
    term.attachCustomKeyEventHandler(onKey);

    // Ctrl + mouse wheel changes the font size (captured before xterm.js turns it into scrolling).
    container.addEventListener('wheel', (ev) => {
      if (!ev.ctrlKey) return;
      ev.preventDefault();
      ev.stopPropagation();
      changeFontSize(ev.deltaY < 0 ? 1 : -1);
    }, { passive: false, capture: true });

    // PuTTY/MobaXterm habit: right click copies the selection, or pastes when nothing is selected.
    container.addEventListener('contextmenu', (ev) => {
      ev.preventDefault();
      if (term.hasSelection()) copySelection(); else send('v');
    });

    new ResizeObserver(scheduleFit).observe(container);
    fitNow();
    send('S' + term.cols + ',' + term.rows);
    term.focus();
  }

  // Focus in/out (ESC[I, ESC[O), cursor position report (ESC[row;colR), device attributes (ESC[?…c, ESC[>…c).
  const TERMINAL_REPLY = /^\x1b\[(?:[IO]|\d+;\d+R|[?>][\d;]*c)$/;

  function scheduleFit() {
    if (fitPending) return;
    fitPending = true;
    requestAnimationFrame(() => { fitPending = false; fitNow(); });
  }

  function fitNow() {
    if (!fit) return;
    // A hidden tab reports a zero-sized box; fitting then would shrink the remote side to 1x1.
    const dims = fit.proposeDimensions();
    if (!dims || !isFinite(dims.cols) || !isFinite(dims.rows) || dims.cols < 2 || dims.rows < 1) return;
    if (dims.cols !== term.cols || dims.rows !== term.rows) fit.fit();
  }

  const MIN_FONT = 6;
  const MAX_FONT = 40;
  let defaultFontSize = 14;
  let zoomTimer = null;

  function changeFontSize(delta) {
    setFontSize(term.options.fontSize + delta);
  }

  function setFontSize(size) {
    size = Math.max(MIN_FONT, Math.min(MAX_FONT, Math.round(size)));
    if (size !== term.options.fontSize) {
      term.options.fontSize = size;
      fitNow();
      send('z' + size);
    }
    showZoom(size);
  }

  function showZoom(size) {
    const badge = document.getElementById('zoom');
    badge.textContent = size + ' px';
    badge.classList.add('visible');
    clearTimeout(zoomTimer);
    zoomTimer = setTimeout(() => badge.classList.remove('visible'), 900);
  }

  function copySelection() {
    send('c' + term.getSelection());
    term.clearSelection();
  }

  function onKey(ev) {
    if (ev.type !== 'keydown') return true;
    const key = ev.key.toLowerCase();
    const handled = () => { ev.preventDefault(); return false; };

    if (ev.ctrlKey && !ev.altKey) {
      if (key === 'c' && (ev.shiftKey || term.hasSelection())) {
        if (term.hasSelection()) copySelection();
        return handled();
      }
      // preventDefault stops the browser's native paste event from pasting a second time.
      if (key === 'v') { send('v'); return handled(); }
      if (key === 'tab') { send(ev.shiftKey ? 'kprevtab' : 'knexttab'); return handled(); }
      // Chrome-style tab navigation: Ctrl+PgDn/PgUp, Ctrl+1..8, Ctrl+9 = last.
      if (!ev.shiftKey && key === 'pagedown') { send('knexttab'); return handled(); }
      if (!ev.shiftKey && key === 'pageup') { send('kprevtab'); return handled(); }
      const digit = /^(?:Digit|Numpad)([1-9])$/.exec(ev.code);
      if (!ev.shiftKey && digit) { send('ktab:' + digit[1]); return handled(); }
      if (ev.shiftKey && key === 't') { send('knewtab'); return handled(); }
      if (ev.shiftKey && key === 'w') { send('kclosetab'); return handled(); }
      if (ev.shiftKey && key === 'm') { send('kmultiexec'); return handled(); }
      // Font size, same keys as Windows Terminal.
      if (key === '=' || key === '+') { changeFontSize(1); return handled(); }
      if (key === '-') { changeFontSize(-1); return handled(); }
      if (key === '0') { setFontSize(defaultFontSize); return handled(); }
    }
    if (ev.shiftKey && key === 'insert') { send('v'); return handled(); }
    // F11: the panel goes full screen (in its own window).
    if (key === 'f11' && !ev.ctrlKey && !ev.altKey && !ev.shiftKey) { send('kfullscreen'); return handled(); }
    return true;
  }

  send('H');
})();
