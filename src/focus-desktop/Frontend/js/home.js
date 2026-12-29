(() => {
  const $ = (id) => document.getElementById(id);
  const bridge = window.chrome.webview;
  const token = location.hash.slice(1);
  const prefs = $('prefs');
  const detached = location.search === '?settings';
  if (detached) {
    document.body.classList.add('settings-only');
    delete document.body.dataset.loading;
    new ResizeObserver(() => {
      if (prefs.open) send('resize', { height: Math.ceil(prefs.getBoundingClientRect().height) });
    }).observe(prefs);
  }
  const task = $('task');
  const photo = $('photo');
  let seq = 0, state, options, goalId = 0, appearanceId = 0, composing = false, toast;
  let lastGoal = '', failedPhoto = '';

  function send(type, payload = {}) {
    bridge.postMessage({ type, id: ++seq, token, ...payload });
    return seq;
  }

  document.body.inert = true;
  const folder = $('first');
  folder.id = 'studyFolder';
  const actions = folder.parentElement;
  actions.className = 'pref-actions';
  const shortcut = document.createElement('kbd');
  shortcut.textContent = 'Esc';
  shortcut.setAttribute('aria-hidden', 'true');
  $('closePrefs').prepend(shortcut);
  $('closePrefs').setAttribute('aria-label', '关闭设置');
  actions.querySelector('small').remove();
  folder.title = '打开学习文件夹';
  folder.onclick = () => send('studyFolder');
  const software = document.createElement('button');
  software.id = 'softwareManager';
  software.title = '添加、移除或排列左侧软件';
  software.onclick = () => send('manageSoftware');
  folder.before(software);
  $('forced').title = '开启后预选 30 分钟，专注段内不能暂停、重置或更改时长';
  $('upload').remove();
  $('saveStatus').textContent = '自定义照片仅保存在本机。';
  const paths = {
    apps: 'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z',
    folder: 'M3 7V5a2 2 0 0 1 2-2h5l3 4h6a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7Zm0 3h18',
    circle: 'M12 2a10 10 0 1 0 .001 0',
    pencil: 'M4 16 16 4q1-1 2 0l2 2q1 1 0 2L8 20l-5 1Z M14 6l4 4',
    check: 'M4 12l5 5L20 6',
    lock: 'M5 10h14v11H5zM8 10V7a4 4 0 0 1 8 0v3m-4 5v2',
    play: 'M6 4 19 12 6 20Z',
    pause: 'M6 5h3v14H6zm9 0h3v14h-3z',
  };
  function icon(key) {
    const fill = key === 'play' || key === 'pause' ? 'currentColor' : 'none';
    return `<svg viewBox="0 0 24 24" aria-hidden="true"><path stroke="currentColor" stroke-width="1.75"
      stroke-linecap="round" stroke-linejoin="round" fill="${fill}" d="${paths[key]}"/></svg>`;
  }
  software.innerHTML = icon('apps') + '软件管理';
  folder.innerHTML = icon('folder') + '打开学习文件夹';
  const pad = (n) => String(n).padStart(2, '0');
  const fmt = (n) => pad(Math.floor(n / 60)) + ':' + pad(n % 60);
  const time = (date) => pad(date.getHours()) + ':' + pad(date.getMinutes());
  function setText(id, text) {
    const element = $(id);
    if (element.textContent !== text) element.textContent = text;
  }

  function renderTimers(s) {
    const now = new Date();
    setText('clock', time(now));
    setText('date', now.getMonth() + 1 + '月' + now.getDate() + '日　星期' + '日一二三四五六'[now.getDay()]);
    setText('elapsed', pad(Math.floor(s.freeSeconds / 3600)) + ':' + fmt(s.freeSeconds % 3600));
    const freeLabel = s.freeRunning ? '暂停' : s.freeStarted ? '继续' : '开始';
    const play = $('playFree');
    if (play.dataset.state === undefined || play.title !== freeLabel + '自由计时') {
      play.dataset.state = s.freeRunning ? 'pause' : '';
      play.innerHTML = icon(s.freeRunning ? 'pause' : 'play') + freeLabel;
      play.title = freeLabel + '自由计时';
    }

    const paused = s.phase && !s.running;
    setText('phase', paused ? '已暂停' : s.forced && s.phase < 2 ? '强制专注' :
      ['准备专注', '专注中', '小憩', '长憩'][s.phase]);
    setText('remaining', fmt(s.remaining));
    const arc = document.querySelector('.arc');
    const dash = 100 * s.remaining / s.duration + ' 100';
    if (arc.getAttribute('stroke-dasharray') !== dash) arc.setAttribute('stroke-dasharray', dash);
    const cycles = $('cycles');
    const current = ((s.phase > 1 ? s.round - 1 : s.round) % s.cycles) + 1;
    if (cycles.childElementCount !== s.cycles || +cycles.dataset.current !== current) {
      cycles.dataset.current = current;
      cycles.innerHTML = Array.from({ length: s.cycles },
        (_, i) => '<i class="' + (i < current ? 'lit' : '') + '"></i>').join('');
    }
    cycles.title = '已完成 ' + s.round + ' 轮，每 ' + s.cycles + ' 轮长休息';
    $('forced').setAttribute('aria-checked', s.forced);
    $('reset').hidden = !s.phase;
    $('reset').disabled = s.locked;
    $('start').disabled = $('forced').disabled = s.preparing || s.locked;
    $('start').dataset.state = s.running && !s.locked ? 'pause' : '';
    const label = s.locked ? '专注中' : s.running ? '暂停' : s.phase ? '继续' : '开始专注';
    if (s.preparing) setText('start', '等待进入专注桌面');
    else if ($('start').textContent !== label)
      $('start').innerHTML = icon(s.locked ? 'lock' : s.running ? 'pause' : 'play') + label;
    for (const b of $('modes').children) {
      b.classList.toggle('chosen', +b.dataset.min === s.work);
      b.disabled = s.preparing || s.running || s.locked;
    }
    const end = time(new Date(+now + s.remaining * 1000));
    const next = s.phase > 1 ? '随后专注 ' + s.work :
      '随后休息 ' + ((s.round + 1) % s.cycles ? s.shortBreak : s.longBreak);
    setText('warning', s.preparing ? '进入专注桌面后可使用番茄钟' : s.forced && s.phase < 2 ?
      (s.configureOnly ? (s.locked ? '强制专注至 ' + end + '，结束后可验证退出' :
        '开始后 ' + s.work + ' 分钟内无法暂停、重置或退出') : '专注段内无法暂停、重置或更改时长') :
      (paused ? '计时已暂停' : '预计 ' + end + ' 结束') + ' · ' + next + ' 分钟');
  }

  $('modes').innerHTML = [15, 25, 30, 45, 60]
    .map((n) => `<button title="${n} 分钟" data-min="${n}">${n}</button>`).join('');
  $('modes').onclick = (e) => {
    if (e.target.dataset.min) send('pomo.mode', { minutes: +e.target.dataset.min });
  };
  $('start').onclick = () => send(state.running ? 'pomo.pause' : 'pomo.start');
  $('reset').onclick = () => send('pomo.reset');
  $('forced').onclick = () => send('pomo.forced', { enabled: !state.forced });
  $('playFree').onclick = () => send(state.freeRunning ? 'free.pause' : 'free.start');
  $('clearFree').onclick = () => send('free.reset');
  document.addEventListener('keydown', (e) => {
    if (!state || prefs.open || e.isComposing || e.code !== 'Space' || e.ctrlKey || e.altKey || e.metaKey ||
        e.target.closest('input,textarea,[contenteditable],button:focus-visible')) return;
    e.preventDefault();
    if (!e.repeat) $('playFree').click();
  });

  function renderGoal(done) {
    $('done').disabled = !task.value.trim();
    if ($('done').getAttribute('aria-pressed') === String(done) && $('done').firstElementChild) return;
    $('done').setAttribute('aria-pressed', done);
    $('done').innerHTML = icon(done ? 'check' : 'circle');
    $('done').title = done ? '取消完成' : '标记完成';
  }
  function saveGoal(done) {
    lastGoal = task.value;
    renderGoal(done);
    goalId = send('goal', { goal: task.value, done });
  }
  function goalEdited() {
    if (task.value !== lastGoal) saveGoal(false);
  }
  task.addEventListener('compositionstart', () => (composing = true));
  task.addEventListener('compositionend', () => {
    composing = false;
    goalEdited();
  });
  task.oninput = (e) => {
    if (!composing && !e.isComposing) goalEdited();
  };
  task.onkeydown = (e) => {
    if (e.key === 'Enter' && !e.isComposing && !composing && e.keyCode !== 229) task.blur();
  };
  $('editTask').innerHTML = icon('pencil');
  $('editTask').onclick = () => {
    task.focus();
    task.select();
  };
  $('done').onclick = () => saveGoal($('done').getAttribute('aria-pressed') !== 'true');

  function appearance(a) {
    options = a;
    for (const key of ['frost', 'shade']) {
      const unit = key === 'frost' ? 'px' : '%';
      $(key).value = a[key];
      $(key + 'Value').textContent = a[key] + unit;
      document.body.style.setProperty('--' + key, a[key] + unit);
    }
    for (const key of ['showTask', 'showQuote']) $(key).setAttribute('aria-checked', a[key]);
    $('quote').hidden = !a.showQuote;
    $('intention').hidden = !a.showTask;
    if (a.photoUrl !== (photo.getAttribute('src') || '')) {
      for (const img of [photo, $('sample')]) {
        if (a.photoUrl) img.src = a.photoUrl;
        else img.removeAttribute('src');
      }
    }
    const custom = a.scene === 'choose' && !!a.photoUrl;
    document.body.dataset.scene = a.scene;
    document.body.classList.toggle('hasPhoto', custom);
    for (const id of ['tide', 'stars', 'dunes', 'choose']) $(id).setAttribute('aria-pressed', a.scene === id);
    $('shadeLine').hidden = !custom;
    $('sample').hidden = $('removePhoto').hidden = !a.photoUrl;
    $('choose').querySelector('svg').style.display = a.photoUrl ? 'none' : '';
    $('chooseLabel').textContent = custom ? '更换照片' : a.photoUrl ? '我的照片' : '选择照片';
  }
  function change(patch) {
    appearance({ ...options, ...patch });
    $('saveStatus').textContent = '正在保存…';
    appearanceId = send('appearance', { appearance: options });
  }
  photo.onerror = () => {
    if (!options.photoUrl) return;
    failedPhoto = options.photoUrl;
    send('photoFailed', { photoUrl: failedPhoto });
  };
  for (const key of ['frost', 'shade']) $(key).oninput = (e) => change({ [key]: +e.target.value });
  for (const key of ['showTask', 'showQuote']) $(key).onclick = () => change({ [key]: !options[key] });
  for (const scene of ['tide', 'stars', 'dunes']) $(scene).onclick = () => change({ scene });
  $('choose').onclick = () => {
    if (options.photoUrl && options.scene !== 'choose') change({ scene: 'choose' });
    else send('import');
  };
  $('removePhoto').onclick = () => send('remove');
  $('defaults').onclick = () => change({ scene: 'tide', frost: 26, shade: 48 });
  $('closePrefs').onclick = () => prefs.close();
  prefs.onpointerdown = (e) => {
    if (e.target !== prefs) return;
    const r = prefs.getBoundingClientRect();
    if (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom) prefs.close();
  };

  const panel = $('removeApps');
  const list = $('removalList');
  let appList, armed;

  function disarm() {
    if (!armed) return;
    armed.closest('.app-row').classList.remove('confirming');
    armed.textContent = '移除';
    armed = null;
  }

  function showApps(open) {
    disarm();
    panel.hidden = $('backPrefs').hidden = $('appCount').hidden = !open;
    $('prefTitle').textContent = open ? '移除软件' : '桌面设置';
    $('fullSettings').open = false;
    prefs.scrollTop = 0;
    if (open) {
      for (const badge of list.querySelectorAll('.app-badge:not(:has(img))')) {
        const image = new Image();
        image.alt = '';
        image.onload = () => badge.replaceChildren(image);
        image.src = 'app-icon/' + encodeURIComponent(badge.dataset.id);
      }
      $('backPrefs').focus();
    }
  }
  $('backPrefs').onclick = () => showApps(false);
  prefs.onclose = () => {
    showApps(false);
    if (detached) send('close');
  };
  prefs.addEventListener('cancel', (e) => {
    if (panel.hidden) return;
    e.preventDefault();
    if (armed) disarm();
    else showApps(false);
  });

  function renderSettings(settings) {
    const key = JSON.stringify(settings.apps);
    if (appList === key) return;
    appList = key;
    software.title = '从左侧软件栏移除入口';
    software.innerHTML = icon('apps') + '移除软件';
    software.onclick = () => showApps(true);
    $('fullSettings').hidden = false;
    $('fullSettings').ontoggle = (e) => {
      if (e.target.open) e.target.scrollIntoView({ block: 'nearest' });
    };
    $('settingsPath').textContent = settings.shortcut;
    $('appCount').textContent = settings.apps.length;
    const scroll = list.scrollTop;
    list.replaceChildren();
    if (!settings.apps.length) list.textContent = '软件栏为空';
    for (const app of settings.apps) {
      const row = document.createElement('div');
      row.className = 'app-row';
      const badge = document.createElement('span');
      badge.className = 'app-badge';
      badge.textContent = Array.from(app.displayName)[0];
      badge.dataset.id = app.id;
      const label = document.createElement('span');
      label.className = 'app-name';
      label.title = label.textContent = app.displayName;
      const remove = document.createElement('button');
      remove.className = 'remove';
      remove.textContent = '移除';
      const cancel = document.createElement('button');
      cancel.className = 'cancel';
      cancel.textContent = '取消';
      cancel.onclick = disarm;
      remove.onclick = () => {
        if (armed === remove) {
          disarm();
          send('removeSoftware', { entryId: app.id });
          return;
        }
        disarm();
        armed = remove;
        row.classList.add('confirming');
        remove.textContent = '确认移除';
      };
      row.append(badge, label, remove, cancel);
      list.append(row);
    }
    list.scrollTop = scroll;
    if (!panel.hidden) showApps(true);
  }

  bridge.addEventListener('message', ({ data: s }) => {
    if (s.type === 'preferences' && detached) {
      prefs.style.maxHeight = s.maxHeight + 'px';
      renderSettings(s.settings);
      if (s.ack >= appearanceId) {
        appearance(s.appearance);
        if (appearanceId) $('saveStatus').textContent = '外观已保存到本机。';
        appearanceId = 0;
      }
      document.body.inert = false;
      if (!prefs.open) prefs.showModal();
      return;
    }
    if (s.type === 'softwareChanged') return renderSettings(s.settings);
    if (s.type === 'settings') return prefs.open ? prefs.close() : prefs.showModal();
    if (s.type === 'softwareSaved' || s.type === 'closeSettings') return prefs.close();
    if (s.type === 'error') {
      if (!panel.hidden) showApps(false);
      if (prefs.open) $('saveStatus').textContent = s.message;
      else {
        clearTimeout(toast);
        $('notice').textContent = s.message;
        $('notice').hidden = false;
        toast = setTimeout(() => ($('notice').hidden = true), 2300);
      }
      return;
    }
    if (s.type !== 'snapshot' || s.version <= state?.version) return;
    const first = !state;
    state = s;
    setText('quote', s.quote);
    renderTimers(s);
    if (s.settings) renderSettings(s.settings);
    if (!composing && s.ack >= goalId) {
      lastGoal = s.goal;
      if (task.value !== s.goal) task.value = s.goal;
      renderGoal(s.done);
    }
    if (s.ack >= appearanceId) {
      const matches = JSON.stringify(options) === JSON.stringify(s.appearance);
      if (failedPhoto && failedPhoto === options.photoUrl && !s.appearance.photoUrl) {
        $('saveStatus').textContent = '照片无法显示，已移除。';
        failedPhoto = '';
      } else if ((appearanceId && matches) || (options && options.photoUrl !== s.appearance.photoUrl))
        $('saveStatus').textContent = '外观已保存到本机。';
      appearanceId = 0;
      if (!matches) appearance(s.appearance);
    }
    if (first) revealHome();
  });

  async function revealHome() {
    // Keep the native background until the selected wallpaper and timer are ready.
    const scene = options.scene;
    const image = scene === 'choose' ? photo : new Image();
    if (scene === 'stars' || scene === 'dunes') image.src = './assets/wallpapers/' + scene + '.webp';
    if (image.src) await image.decode().catch(() => {});
    requestAnimationFrame(() => {
      delete document.body.dataset.loading;
      document.body.inert = false;
      send('painted');
    });
  }
  send('ready');
})();
