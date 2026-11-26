// Client-side syntax highlighting, painted with xterm.js decorations so the byte stream from the
// server is never modified.
//
// Two kinds of lines:
//  - Command lines: lines where the user typed. The cursor column at the first keystroke marks the
//    end of the prompt; after it, the command word, -flags, "strings" and | && ; get colors.
//  - Output lines: keyword rules (errors, warnings, success, IPs, URLs).
// Text the server already colored is left alone, and nothing happens in the alternate screen
// (vi, top, less...).
(() => {
  'use strict';

  const MAX_SCAN_LINES = 2000;
  // Words after which the next word is also a command: "sudo kubectl ...", "watch kubectl ...".
  const COMMAND_PREFIXES = new Set(['sudo', 'doas', 'time', 'watch', 'nohup', 'nice', 'exec', 'xargs', 'env']);

  window.MMHighlighter = function (term, initialTheme) {
    // Colors come from the terminal theme, so they are rebuilt when the app switches light/dark.
    let colors;
    let outputRules;
    function buildRules(theme) {
      colors = {
        command: theme.yellow,
        flag: theme.blue,
        string: theme.green,
        operator: theme.magenta,
      };
      outputRules = [
        { re: /\bhttps?:\/\/[^\s'"<>]+/g, color: theme.blue },
        { re: /\b(?:\d{1,3}\.){3}\d{1,3}(?:\/\d{1,2})?(?::\d{1,5})?\b/g, color: theme.cyan },
        {
          re: /\b(?:errors?|failed|failure|fatal|denied|refused|unreachable|critical|panic|exception|timed out|timeout|not found|no such file or directory|crashloopbackoff|imagepullbackoff|errimagepull|createcontainererror|oomkilled|evicted)\b/gi,
          color: theme.red,
        },
        {
          re: /\b(?:warn(?:ing)?s?|deprecated|pending|retry(?:ing)?|degraded|containercreating|terminating|unknown)\b/gi,
          color: theme.yellow,
        },
        {
          re: /\b(?:ok|success(?:ful(?:ly)?)?|succeeded|done|passed|active|running|ready|enabled|healthy|completed)\b/gi,
          color: theme.green,
          // kubectl's column header, not a state.
          skip: new Set(['READY']),
        },
      ];
    }
    buildRules(initialTheme);

    let enabled = false;
    let entries = [];        // { marker, decorations[] }, in line order
    let commandLines = [];   // { marker, col } where the user typed
    let scanMarker = null;   // first line to (re)scan next time
    let minDirty = null;
    let pending = false;
    const cell = term.buffer.active.getNullCell();

    term.onWriteParsed(schedule);
    term.onCursorMove(() => {
      const buf = term.buffer.active;
      const abs = buf.baseY + buf.cursorY;
      // Something is rewriting lines above the last scan (history recall, redraws): rescan from there.
      if (scanMarker && !scanMarker.isDisposed && abs < scanMarker.line)
        minDirty = minDirty === null ? abs : Math.min(minDirty, abs);
      schedule();
    });
    term.buffer.onBufferChange(schedule);
    // clear / reset: drop everything so stale colors never land on new text.
    term.parser.registerCsiHandler({ final: 'J' }, (params) => {
      if (params[0] === 2 || params[0] === 3) reset();
      return false;
    });
    term.parser.registerEscHandler({ final: 'c' }, () => { reset(); return false; });

    function setEnabled(on) {
      enabled = on;
      reset();
      if (on) schedule();
    }

    /** Called with every keystroke sent to the backend, before the echo arrives. */
    function noteInput() {
      const buf = term.buffer.active;
      if (buf.type !== 'normal') return;
      const abs = buf.baseY + buf.cursorY;
      const last = commandLines[commandLines.length - 1];
      if (last && !last.marker.isDisposed && last.marker.line === abs) return;
      const marker = term.registerMarker(0);
      if (!marker) return;
      commandLines.push({ marker, col: buf.cursorX });
      if (commandLines.length > 500) commandLines = commandLines.filter((c) => !c.marker.isDisposed).slice(-300);
    }

    function reset() {
      for (const e of entries) {
        e.decorations.forEach((d) => d.dispose());
        e.marker.dispose();
      }
      entries = [];
      if (scanMarker) scanMarker.dispose();
      scanMarker = null;
      minDirty = null;
    }

    function schedule() {
      if (pending || !enabled) return;
      pending = true;
      requestAnimationFrame(scan);
    }

    function scan() {
      pending = false;
      if (!enabled) return;
      const buf = term.buffer.active;
      if (buf.type !== 'normal') return;

      const cursorAbs = buf.baseY + buf.cursorY;
      let from = scanMarker && !scanMarker.isDisposed ? scanMarker.line : buf.baseY;
      if (minDirty !== null) {
        from = Math.min(from, minDirty);
        minDirty = null;
      }
      from = Math.max(0, Math.min(from, cursorAbs), cursorAbs - MAX_SCAN_LINES);
      const to = Math.min(buf.length - 1, from + MAX_SCAN_LINES);

      clearFrom(from);
      for (let y = from; y <= to; y++) decorateLine(buf, y, cursorAbs);

      // The cursor line may still change (typing, progress bars), so it is always rescanned.
      if (scanMarker) scanMarker.dispose();
      scanMarker = term.registerMarker(0) || null;
      if (entries.length > 5000) entries = entries.filter((e) => !e.marker.isDisposed);
    }

    function clearFrom(line) {
      for (let i = entries.length - 1; i >= 0; i--) {
        const e = entries[i];
        if (!e.marker.isDisposed && e.marker.line < line) break;
        e.decorations.forEach((d) => d.dispose());
        e.marker.dispose();
        entries.splice(i, 1);
      }
    }

    function promptEndFor(buf, y) {
      for (let i = commandLines.length - 1; i >= 0; i--) {
        const c = commandLines[i];
        if (c.marker.isDisposed) continue;
        if (c.marker.line === y) return c.col;
        if (c.marker.line < y) break;
      }
      // A long command wraps onto the next row: that row is all command.
      const line = buf.getLine(y);
      if (line && line.isWrapped && y > 0 && promptEndFor(buf, y - 1) !== null) return 0;
      return null;
    }

    function decorateLine(buf, y, cursorAbs) {
      const line = buf.getLine(y);
      if (!line) return;

      // Rebuild the text with a char -> cell map (wide chars take two cells).
      let text = '';
      const colOf = [];
      const widthOf = [];
      const plain = [];
      for (let x = 0; x < term.cols; x++) {
        if (!line.getCell(x, cell)) break;
        const w = cell.getWidth();
        if (w === 0) continue;
        const chars = cell.getChars() || ' ';
        const isPlain = cell.isFgDefault() && !cell.isInverse();
        for (let k = 0; k < chars.length; k++) {
          colOf.push(x);
          widthOf.push(w);
          plain.push(isPlain);
        }
        text += chars;
      }
      if (text.trim().length === 0) return;

      const spans = [];
      const taken = new Uint8Array(text.length);
      const add = (start, end, color) => {
        if (end <= start) return;
        for (let i = start; i < end; i++) if (taken[i] || !plain[i]) return;
        taken.fill(1, start, end);
        spans.push({ start, end, color });
      };

      const promptCol = promptEndFor(buf, y);
      if (promptCol !== null) {
        let offset = colOf.findIndex((c) => c >= promptCol);
        if (offset >= 0) commandSpans(text.substring(offset), offset, add);
      } else {
        for (const rule of outputRules) {
          rule.re.lastIndex = 0;
          let m;
          while ((m = rule.re.exec(text))) {
            if (rule.skip && rule.skip.has(m[0])) continue;
            add(m.index, m.index + m[0].length, rule.color);
          }
        }
      }
      if (spans.length === 0) return;

      const marker = term.registerMarker(y - cursorAbs);
      if (!marker) return;
      const decorations = [];
      for (const s of spans) {
        const x0 = colOf[s.start];
        const x1 = colOf[s.end - 1] + widthOf[s.end - 1];
        const d = term.registerDecoration({ marker, x: x0, width: x1 - x0, foregroundColor: s.color });
        if (d) decorations.push(d);
      }
      entries.push({ marker, decorations });
    }

    function commandSpans(s, offset, add) {
      const token = /("(?:[^"\\]|\\.)*"?|'[^']*'?)|(\|\||&&|[|;&]|>>?|<)|(\S+)/g;
      let expectCommand = true;
      let m;
      while ((m = token.exec(s))) {
        const start = offset + m.index;
        const end = start + m[0].length;
        if (m[1]) {
          add(start, end, colors.string);
        } else if (m[2]) {
          add(start, end, colors.operator);
          expectCommand = true;
        } else if (expectCommand) {
          add(start, end, colors.command);
          expectCommand = COMMAND_PREFIXES.has(m[3]);
        } else if (/^--?[A-Za-z]/.test(m[3])) {
          // Color "--namespace" but not the "=value" part.
          const eq = m[3].indexOf('=');
          add(start, eq > 0 ? start + eq : end, colors.flag);
        }
      }
    }

    /** Re-paint everything with the new theme's colors. */
    function setTheme(theme) {
      buildRules(theme);
      setEnabled(enabled);
    }

    return { setEnabled, noteInput, setTheme };
  };
})();
