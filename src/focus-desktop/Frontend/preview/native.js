// Visual-preview adapter only. Production has no access to this demo transport.
(() => {
  const bridge = window.chrome?.webview;
  if (!bridge) return;
  document.body.classList.add('native');
  $('saveStatus').textContent = '照片仅保存在此预览版的本地数据中。';
  let lastState = '';
  function update() {
    const rail = !$('side').hidden;
    document.body.style.setProperty('--rail', rail ? '88px' : '0px');
    const state = JSON.stringify({
      type: 'bars',
      tabs: webTabs().map(({ id, name }) => ({ id, name, ...badge(name) })),
      apps: cfg.apps.map((id) => ({ id, name: software[id], ...badge(software[id]) })),
      active: activeFile() ? 'files' : active,
      external,
      rail,
      mini: $('mini').hidden ? '' : $('mini').textContent,
      time: $('railTime').textContent,
    });
    if (lastState !== state) {
      lastState = state;
      bridge.postMessage(JSON.parse(state));
    }
  }
  const changes = new MutationObserver(update);
  for (const id of ['tabs', 'mini', 'railTime', 'side'])
    changes.observe($(id), { childList: true, attributes: true, attributeFilter: ['hidden'] });
  bridge.addEventListener('message', ({ data: { action, value } }) => {
    if (modal.open || prefs.open) {
      if (action === 'settings' && prefs.open) prefs.close();
      return;
    }
    if (action === 'tab') activate(value);
    else if (action === 'app') activate(active, value);
    else if (action === 'close') {
      tabs = tabs.filter((t) => t.id !== value);
      activate(active === value ? 'home' : active, external);
    } else if (action === 'settings') $('prefsButton').click();
    else if (['rail', 'add', 'back', 'volume', 'sun'].includes(action)) $(action).click();
    update();
  });
  update();
})();
