(() => {
  try {
  const term = new Terminal({cursorBlink:true, fontSize:14, scrollback:4000, fontFamily:'Cascadia Mono, Consolas, monospace', theme:{background:'#0c1017', foreground:'#e5ecf7'}});
  const fit = new FitAddon.FitAddon();
  term.loadAddon(fit);
  const root = document.getElementById('terminal');
  term.open(root);
  const post = value => window.chrome.webview.postMessage(value);
  term.onData(data => post('I'+data));
  term.onResize(({cols,rows}) => post('R'+cols+','+rows));
  window.chrome.webview.addEventListener('message', e => {
    const bytes = Uint8Array.from(atob(e.data), c => c.charCodeAt(0));
    term.write(bytes);
  });
  new ResizeObserver(() => {if(root.clientWidth>30 && root.clientHeight>30) fit.fit();}).observe(root);
  fit.fit(); post('READY'); term.focus();
  } catch (error) { window.chrome.webview.postMessage("BOOT_FAILED"); }
})();
