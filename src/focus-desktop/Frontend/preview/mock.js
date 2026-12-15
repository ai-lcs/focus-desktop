const $ = (id) => document.getElementById(id);
const paths = {
  circle: 'M12 2a10 10 0 1 0 .001 0',
  pencil: 'M4 16 16 4q1-1 2 0l2 2q1 1 0 2L8 20l-5 1Z M14 6l4 4',
  panel: 'M5 4h14q2 0 2 2v12q0 2-2 2H5q-2 0-2-2V6q0-2 2-2M9 4v16',
  home: 'M3 10 12 3 21 10V20h-6v-7H9v7H3Z',
  folder: 'M2 8V6q0-2 2-2h5l2 2h8q2 0 2 2v1H4q-2 0-2 2v7q0 2 2 2h15q2 0 2-2V9M2 8v5',
  plus: 'M5 12h14M12 5v14',
  x: 'M6 6l12 12M6 18 18 6',
  watch: 'M12 5a8 8 0 1 0 .001 0M10 2h4M12 2v3m6 2 2-2m-8 8 3-4',
  timer: 'M12 3a9 9 0 1 0 9 9M12 3v9h9M16 4l.1.1M19.9 7.6l.1.1',
  reset: 'M3 10a9 9 0 1 1 2 8M3 4v6h6',
  volume: 'M3 9h4l5-4v14l-5-4H3zM16 9q3 3 0 6M19 6q6 6 0 12',
  mute: 'M3 9h4l5-4v14l-5-4H3zM16 10l5 5m-5 0 5-5',
  sun: 'M12 7a5 5 0 1 0 .001 0M12 1v2m0 18v2M1 12h2m18 0h2M4 4l1.5 1.5m13 13L20 20M4 20l1.5-1.5m13-13L20 4',
  battery: 'M2 7h17v10H2zM22 11v2M5 10h10v4H5zM5 12h10',
  exit: 'M10 4H4v16h6M9 12h12m-5-5 5 5-5 5',
  lock: 'M5 10h14v11H5zM8 10V7a4 4 0 0 1 8 0v3m-4 5v2',
  setup: 'M3 6h5m4 0h9M3 17h9m4 0h5M10 4a2 2 0 1 0 .01 0M14 15a2 2 0 1 0 .01 0',
  file: 'M5 3h9l5 5v13H5zM14 3v6h5M9 13h6m-6 4h4',
  globe: 'M12 3a9 9 0 1 0 .001 0M3 12h18M12 3q-8 9 0 18 8-9 0-18',
  left: 'M20 12H4m7-7-7 7 7 7',
  check: 'M4 12l5 5L20 6',
  code: 'M9 7l-5 5 5 5m6-10 5 5-5 5',
  play: 'M6 4 19 12 6 20Z',
  pause: 'M6 5h3v14H6zm9 0h3v14h-3z',
};
const logos = {
  bili: '<g fill="none" stroke="#ff78a5" stroke-width="2.2" stroke-linecap="round"><rect x="2" y="6" width="20" height="15" rx="4"/><path d="M7 2l4 4m6-4-4 4M8 12v3m8-3v3"/></g>',
  chat:
    '<g stroke="currentColor" stroke-width="1.35" fill="none" stroke-linejoin="round">' +
    Array.from(
      { length: 6 },
      (_, i) =>
        '<path transform="rotate(' +
        60 * i +
        ' 12 12)" d="M8.8 13.85V6.6a4.9 4.9 0 0 1 9.16-2.2l.35.63M8.8 13.85l3.2 1.85"/>',
    ).join('') +
    '</g>',
  studio:
    '<path fill="#83b1ff" d="M11 1Q12.8 10.7 21 12Q12.6 13.6 11 23Q9.4 13.5 1 12Q9.4 10.6 11 1"/><path fill="#bf9bff" d="M19 1Q19.6 4.4 23 5Q19.6 5.6 19 9Q18.3 5.6 15 5Q18.3 4.4 19 1"/>',
  deep: '<path fill="#509bff" d="M22.9 5.8c-1.5-.6-2.5.1-3.1 1.2-.8-.8-2-.8-2.8-.3.4 1.7 1.1 2.7 2.2 3-.8 2-2.4 2.9-4.2 2.2C12.4 11 10.8 6 6.8 6 2.7 6 .2 9.1 1.3 13.2 2.6 18.1 8.8 21.4 14 19c1.8.7 3.1 1 4.7.6l-2.1-2.3c2.5-1.8 3.8-4 4.1-7.3 2-.8 2.5-2.2 2.2-4.2M4 10c3.9-2 5.7 3.5 8.2 5.5-3.8.5-7-2.4-8.2-5.5"/><circle cx="6.4" cy="11" r=".7" fill="#509bff"/>',
  book: '<g stroke="currentColor" fill="none" stroke-width="1.65"><path d="M2 18a10 10 0 1 1 20 0M5 18a7 7 0 0 1 14 0M8 18a4 4 0 1 1 8 0M11 18a1 1 0 0 1 2 0M2 15h20"/></g>',
  files:
    '<path fill="#ffca62" d="M1 6q0-2 2-2h6l2 2h10q2 0 2 2v10q0 2-2 2H3q-2 0-2-2Z"/><path fill="#fff1bd" d="M3 7.5h18v5H3Z"/><rect x="1" y="9" width="22" height="11" rx="2" fill="#ffb846"/>',
  vscode:
    '<path fill="#3caaff" d="M17 1 7 10 3 7 1 9l4 3-4 4 2 2 4-3 10 8 5-2V3zM16 7v10l-7-5Z" fill-rule="evenodd"/>',
  word: '<rect x="6" y="2" width="16" height="20" fill="#438ffc" rx="2"/><path fill="#265fe0" d="M6 12h16v8H6Z"/><rect x="1" y="6" width="15" height="13" rx="2" fill="#1747a7"/><path d="m4 9 2 7 2.5-6 2.2 6 2-7" stroke="white" fill="none" stroke-width="1.4"/>',
  codex:
    '<rect x="1" y="1" width="22" height="22" rx="6" fill="#f1f6ff"/><path d="m6 8 4 4-4 4m6 0h6" stroke="#213048" stroke-width="2" fill="none" stroke-linecap="round"/>',
};
function icon(k) {
  return (
    '<svg viewBox="0 0 24 24" aria-hidden="true">' +
    (logos[k] ||
      '<path stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" fill="' +
        (['play', 'pause'].includes(k) ? 'currentColor' : 'none') +
        '" d="' +
        (paths[k] || paths.globe) +
        '"/>') +
    '</svg>'
  );
}
const safe = (s) =>
  String(s)
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
const catalog = {
    bili: 'Bilibili',
    chat: 'ChatGPT',
    studio: 'AI Studio',
    deep: 'DeepSeek',
    book: 'NotebookLM',
  },
  software = { vscode: 'VS Code', codex: 'Codex', word: 'Word' };
let cfg = {
  sites: Object.keys(catalog),
  apps: Object.keys(software),
  folder: '学习资料',
  quote: '你想成为怎样的人？',
  phrase: '我发誓我确实有事需要离开这个环境，我要马上回来。',
  mins: [25, 5, 15, 4],
};
let work = 25,
  hard = false,
  phase = 0,
  round = 0,
  until = 0,
  remain = 0,
  elapsed = 0,
  since = 0,
  toastId;
const pad = (n) => String(n).padStart(2, '0'),
  fmt = (n) => pad(Math.floor(n / 60)) + ':' + pad(n % 60);
function notice(t) {
  clearTimeout(toastId);
  $('notice').textContent = t;
  $('notice').hidden = false;
  toastId = setTimeout(() => ($('notice').hidden = true), 2300);
}
const locked = () => hard && phase === 1;
const duration = () => 60000 * (phase < 2 ? work : cfg.mins[phase - 1]);
function drawTimers() {
  const now = new Date(),
    ms = +now;
  const clock = pad(now.getHours()) + ':' + pad(now.getMinutes());
  $('clock').textContent = $('railTime').textContent = clock;
  $('date').textContent =
    now.getMonth() + 1 + '月' + now.getDate() + '日　星期' + '日一二三四五六'[now.getDay()];
  let secs = Math.floor((elapsed + (since ? ms - since : 0)) / 1000);
  $('elapsed').textContent = pad(Math.floor(secs / 3600)) + ':' + fmt(secs % 3600);
  if (until && ms >= until) {
    if (phase === 1) {
      phase = ++round % cfg.mins[3] ? 2 : 3;
      hard = false;
    } else phase = 1;
    until = ms + duration();
    controls();
  }
  const rest = until ? until - ms : phase ? remain : duration();
  const end = new Date(ms + rest);
  const next =
    phase > 1
      ? '随后专注 ' + work + ' 分钟'
      : '随后休息 ' + cfg.mins[(round + 1) % cfg.mins[3] ? 1 : 2] + ' 分钟';
  $('warning').textContent = hard
    ? '专注段内无法暂停、重置或退出'
    : phase && !until
      ? '计时已暂停 · ' + next
      : '预计 ' + pad(end.getHours()) + ':' + pad(end.getMinutes()) + ' 结束 · ' + next;
  $('remaining').textContent = fmt(Math.ceil(rest / 1000));
  document.querySelector('.arc').setAttribute('stroke-dasharray', (100 * rest) / duration() + ' 100');
  $('mini').hidden = (active === 'home' && !external) || (!phase && !since && !elapsed);
  $('mini').innerHTML = phase
    ? icon('timer') + $('remaining').textContent
    : icon('watch') + $('elapsed').textContent;
}
function controls() {
  let f = since ? '暂停' : elapsed ? '继续' : '开始';
  $('playFree').innerHTML = icon(since ? 'pause' : 'play') + f;
  $('playFree').title = f + '自由计时';
  $('phase').textContent =
    phase && !until ? '已暂停' : hard ? '硬性专注' : ['准备专注', '专注中', '小憩', '长憩'][phase];
  $('cycles').innerHTML = Array.from(
    { length: Math.min(12, cfg.mins[3]) },
    (_, i) => '<i class="' + (i <= round % cfg.mins[3] ? 'lit' : '') + '"></i>',
  ).join('');
  $('cycles').title = '已完成 ' + round + ' 轮，每 ' + cfg.mins[3] + ' 轮长休息';
  $('hard').setAttribute('aria-checked', hard);
  $('playFree').dataset.state = since ? 'pause' : '';
  $('start').dataset.state = until && !locked() ? 'pause' : '';

  $('reset').hidden = !phase;
  $('start').disabled = $('reset').disabled = $('hard').disabled = locked();
  $('start').innerHTML = locked()
    ? icon('lock') + '专注中'
    : until
      ? icon('pause') + '暂停'
      : icon('play') + (phase ? '继续' : '开始专注');
  for (const b of $('modes').children) {
    b.classList.toggle('chosen', +b.dataset.min === work);
    b.disabled = !!until;
  }
}
function reset() {
  phase = round = remain = until = 0;
  controls();
  drawTimers();
}
$('modes').innerHTML = [15, 25, 30, 45, 60]
  .map((n) => '<button title="' + n + ' 分钟" data-min="' + n + '">' + n + '</button>')
  .join('');
$('modes').onclick = (e) => {
  if (!until && e.target.dataset.min) {
    work = +e.target.dataset.min;
    reset();
  }
};
$('start').onclick = () => {
  if (locked()) return;
  if (until) {
    remain = Math.max(0, until - Date.now());
    until = 0;
  } else {
    if (!phase) {
      phase = 1;
      remain = duration();
    }
    until = Date.now() + remain;
  }
  controls();
  drawTimers();
};
$('reset').onclick = () => {
  if (!locked()) reset();
};
$('hard').onclick = () => {
  if (locked()) return;
  hard = !hard;
  if (hard) work = 30;
  reset();
};
$('playFree').onclick = () => {
  if (since) {
    elapsed += Date.now() - since;
    since = 0;
  } else since = Date.now();
  controls();
  drawTimers();
};
$('clearFree').onclick = () => {
  elapsed = since = 0;
  controls();
  drawTimers();
};
let active = 'home',
  external = '',
  tabs = [],
  counter = 0,
  folder = '',
  query = '';
const fixed = [
  { id: 'home', name: '首页', key: 'home' },
  { id: 'files', name: '学习文件', key: 'folder' },
];
const files = {
  '': ['数学分析', 'Java 程序设计', '本周复习计划.md', '课堂笔记.txt', '函数图像.png', '数列与极限.pdf'],
  数学分析: ['微积分讲义.pdf', '习题解答.md'],
  'Java 程序设计': ['面向对象程序设计.pdf', '接口笔记.txt'],
};
function popOff() {
  $('plusmenu').hidden = $('settings').hidden = true;
}
function popup(id, b) {
  popOff();
  let p = $(id);
  p.hidden = false;
  p.style.left =
    Math.max(8, Math.min(innerWidth - p.offsetWidth - 10, b.getBoundingClientRect().left)) + 'px';
}
new ResizeObserver(() => {
  if ($('tabs').clientWidth)
    $('tabs').classList.toggle('overflow', $('tabs').scrollWidth > $('tabs').clientWidth);
}).observe($('tabs'));
function tabBar() {
  $('tabs').innerHTML =
    [...fixed, ...tabs]
      .map(
        (t, i) =>
          '<div class="tab ' +
          (active === t.id && !external ? 'current' : '') +
          '"><button title="' +
          safe(t.name) +
          '" data-tab="' +
          t.id +
          '">' +
          icon(t.key) +
          '<span>' +
          safe(t.name) +
          '</span></button>' +
          (i < 2
            ? ''
            : '<button class="close" title="关闭标签" data-close="' + t.id + '">' + icon('x') + '</button>') +
          '</div>',
      )
      .join('') +
    '<button class="ico" id="add" title="新建标签页">' +
    icon('plus') +
    '</button>';
  $('tabs').classList.toggle('overflow', $('tabs').scrollWidth > $('tabs').clientWidth);
  const selected = $('tabs').querySelector('.current');
  if (selected) {
    let a = selected.getBoundingClientRect(),
      box = $('tabs').getBoundingClientRect();
    if (a.left < box.left) $('tabs').scrollLeft += a.left - box.left;
    else if (a.right > box.right - 36) $('tabs').scrollLeft += a.right - box.right + 36;
  }
  $('back').classList.toggle('current', !external);
  for (let b of $('apps').children) b.classList.toggle('current', external === b.dataset.app);
}
function activate(id, app = '') {
  popOff();
  active = id;
  external = app;
  tabBar();
  let home = id === 'home' && !app;
  $('home').hidden = !home;
  $('other').hidden = home;
  $('other').innerHTML = '';
  if (!home) {
    let tab = tabs.find((t) => t.id === id);
    if (app || (tab && !tab.path)) {
      let name = app ? software[app] : tab.name;
      $('other').innerHTML =
        '<div class="glass placeholder">' +
        icon(app || tab.key) +
        '<h1>' +
        safe(name) +
        '</h1><p>' +
        (app ? '外部软件切换预览 · 未启动本机程序' : '网页标签预览 · 未连接真实网站') +
        '</p><button class="soft" data-return>' +
        icon('left') +
        (app ? '返回 Focus Desk' : '返回首页') +
        '</button></div>';
    } else if (id === 'files') showFiles();
    else preview(tab);
  }
  drawTimers();
  window.scrollTo(0, 0);
}
function openTab(key, path = '', multi = false) {
  let t = tabs.find((t) => (path ? t.path === path : t.key === key));
  if (!t || multi) {
    t = { key, id: 't' + ++counter, path, name: path ? path.split('/').pop() : catalog[key] };
    tabs.push(t);
  }
  activate(t.id);
}
function showFiles() {
  $('other').innerHTML =
    '<div class="glass"><div class="toolbar flex"><button class="soft" id="up">' +
    icon('left') +
    '返回</button><button class="soft" id="root">' +
    icon('folder') +
    '根目录</button><div class="crumb grow">' +
    safe(cfg.folder) +
    (folder ? ' / ' + folder : '') +
    '</div><input id="search" placeholder="搜索当前目录" value="' +
    safe(query) +
    '"></div><div id="rows"></div></div>';
  $('root').onclick = $('up').onclick = () => {
    folder = query = '';
    showFiles();
  };
  $('search').oninput = (e) => {
    query = e.target.value;
    rows();
  };
  function rows() {
    $('rows').innerHTML =
      files[folder]
        .filter((f) => f.toLowerCase().includes(query.toLowerCase()))
        .map(
          (f) =>
            '<button class="file" data-file="' +
            f +
            '">' +
            icon(files[f] ? 'files' : 'file') +
            '<span class="grow">' +
            f +
            '</span><small>' +
            (files[f] ? '文件夹' : f.split('.').pop().toUpperCase()) +
            '</small></button>',
        )
        .join('') || '<p class="dim" style="margin-top:30px">当前目录没有匹配的资料</p>';
  }
  rows();
}
function preview(t) {
  const ext = t.name.split('.').pop(),
    sample = {
      png: '<svg viewBox="0 0 500 210"><path d="M10 105H490M250 5V205" stroke="#a2b5c9"/><path d="M10 105q60-155 120 0t120 0 120 0 120 0" fill="none" stroke="#427adc" stroke-width="3"/></svg>',
      md: '一　复习本周课堂笔记<br>二　整理证明中的关键步骤<br>三　完成课后习题并订正',
      txt: '先写下问题，再尝试独立推导。<br><br>复习时记录自己卡住的步骤。',
      pdf: '第一章　基本概念<br><br>阅读讲义时，先尝试用自己的话解释定义，再通过例题检验理解。<hr><br>例 1　整理本节的关键定义及适用条件。',
    };
  $('other').innerHTML =
    '<div class="glass"><div class="flex between"><button class="soft" data-tab="files">' +
    icon('left') +
    '学习文件</button><small>' +
    ext.toUpperCase() +
    ' · 示例预览</small></div><article class="paper"><h2>' +
    t.name.split('.')[0] +
    '</h2>' +
    sample[ext] +
    '</article></div>';
}
function desk() {
  $('quote').textContent = cfg.quote;

  $('apps').innerHTML = cfg.apps
    .map(
      (k) =>
        '<button title="' +
        safe(software[k]) +
        '" data-app="' +
        k +
        '">' +
        icon(k) +
        safe(software[k]) +
        '</button>',
    )
    .join('');
  $('plusmenu').innerHTML =
    '<small>新建标签页</small>' +
    cfg.sites.map((k) => '<button data-new="' + k + '">' + icon(k) + safe(catalog[k]) + '</button>').join('');
  tabs = cfg.sites.map((key) => ({ key, id: 't' + ++counter, name: catalog[key] }));
  work = cfg.mins[0];
  folder = query = '';
  hard = false;
  reset();
  rail(cfg.apps.length > 0);
  activate('home');
}
function rail(show) {
  $('side').hidden = !show;
  $('rail').setAttribute('aria-expanded', show);
}
$('rail').onclick = () => rail($('side').hidden);
$('back').onclick = () => activate(external ? active : 'home');
document.addEventListener('click', (e) => {
  let b = e.target.closest('button');
  if (!e.composedPath().some((x) => x.matches?.('.pop,#volume,#sun,#add'))) popOff();
  if (!b) return;
  let d = b.dataset;
  if (b.id === 'add') {
    if ($('plusmenu').hidden) popup('plusmenu', b);
    else popOff();
  }
  if (d.tab) activate(d.tab);
  if (d.close) {
    tabs = tabs.filter((t) => t.id !== d.close);
    activate(active === d.close ? 'home' : active, external);
  }

  if (d.new) openTab(d.new, '', true);
  if (d.file) {
    if (files[d.file]) {
      folder = d.file;
      query = '';
      showFiles();
    } else openTab('file', folder + '/' + d.file);
  }
  if (d.app) activate(active, d.app);
  if (d.return !== undefined) activate(external ? active : 'home');
});
$('tabs').onwheel = (e) => {
  if (e.deltaY && $('tabs').scrollWidth > $('tabs').clientWidth) {
    e.preventDefault();
    $('tabs').scrollLeft += e.deltaY;
  }
};
const levels = { volume: 46, sun: 78 };
let mute = false;
for (let k of Object.keys(levels))
  $(k).onclick = () => {
    let p = $('settings');
    if (!p.hidden && p.dataset.kind === k) return popOff();
    p.dataset.kind = k;
    p.innerHTML =
      '<div class="flex between"><h2>' +
      (k === 'volume' ? '系统音量' : '内屏亮度') +
      '</h2><span id="percent"></span></div><div class="flex" style="margin:12px 0"><button id="mute" class="ico" title="切换静音"></button><input type="range" aria-label="调节" class="grow" id="range" value="' +
      levels[k] +
      '"></div><small>原型演示，不改变系统设置</small>';
    function update() {
      $('percent').textContent = levels[k] + '%';
      $('mute').innerHTML = icon(k === 'volume' && mute ? 'mute' : k);
      $('mute').disabled = k === 'sun';
      $('volume').innerHTML = icon(mute ? 'mute' : 'volume');
    }
    $('mute').onclick = () => {
      mute = !mute;
      update();
    };
    $('range').oninput = (e) => {
      levels[k] = +e.target.value;
      if (k === 'volume') mute = levels[k] === 0;
      update();
    };
    update();
    popup('settings', $(k));
  };
const modal = $('modal');
function dialog(title, html, footer) {
  modal.innerHTML =
    '<div class="flex between"><h2>' +
    title +
    '</h2><button class="ico" id="cancel" title="关闭">' +
    icon('x') +
    '</button></div>' +
    html +
    '<footer>' +
    footer +
    '</footer>';
  $('cancel').onclick = () => modal.close();
  if (!modal.open) modal.showModal();
}
$('exit').onclick = () => {
  dialog(
    '确认离开专注环境',
    locked()
      ? '<p>硬性专注进行中，本轮完成后即可退出。</p>'
      : '<p>请完整输入以下句子以退出（Esc 取消）</p><p class="phrase">' +
          safe(cfg.phrase) +
          '</p><input id="phrase" placeholder="输入退出短语" autocomplete="off">',
    '<button class="soft" id="stay">留在这里</button><button id="leave" class="primary" disabled>确认退出</button>',
  );
  $('stay').onclick = () => modal.close();
  if (locked()) return;
  $('phrase').focus();
  $('phrase').oninput = (e) => ($('leave').disabled = e.target.value !== cfg.phrase);
  $('phrase').onkeydown = (e) => {
    if (e.key === 'Enter') $('leave').click();
  };
  $('leave').onclick = () => {
    modal.close();
    notice('退出验证通过 · 演示页面保留');
  };
};

// 一行专注目标，可以留空。
const target = $('task');
function renderGoal() {
  $('done').disabled = !target.value.trim();
  $('done').innerHTML = $('done').getAttribute('aria-pressed') === 'true' ? icon('check') : icon('circle');
  $('done').title = $('done').getAttribute('aria-pressed') === 'true' ? '取消完成' : '标记完成';
  $('editTask').innerHTML = icon('pencil');
}
target.oninput = () => {
  $('done').setAttribute('aria-pressed', false);
  renderGoal();
};
target.onkeydown = (e) => {
  if (e.key === 'Enter' && !e.isComposing) target.blur();
};
$('editTask').onclick = () => {
  target.focus();
  target.select();
};
$('done').onclick = () => {
  $('done').setAttribute('aria-pressed', $('done').getAttribute('aria-pressed') !== 'true');
  renderGoal();
};
renderGoal();

const prefs = $('prefs'),
  photo = $('photo'),
  picker = $('upload');
$('prefsButton').onclick = () => {
  popOff();
  if (!prefs.open) prefs.showModal();
};
$('closePrefs').onclick = () => prefs.close();
prefs.onclick = (e) => {
  if (e.target !== prefs) return;
  const r = prefs.getBoundingClientRect();
  if (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom) prefs.close();
};
const options = { frost: 26, shade: 48, showTask: true, showQuote: true };
function storageError() {
  $('saveStatus').textContent = '浏览器未能保存设置，本次预览仍可使用。';
}
try {
  Object.assign(options, JSON.parse(localStorage.getItem('focus-desk.tide.appearance')));
} catch {
  storageError();
}
function appearance() {
  for (let key of ['frost', 'shade']) {
    const unit = key === 'frost' ? 'px' : '%';
    $(key).value = options[key];
    $(key + 'Value').textContent = $(key).value + unit;
    document.body.style.setProperty('--' + key, $(key).value + unit);
  }
  for (let key of ['showTask', 'showQuote']) $(key).setAttribute('aria-checked', options[key]);
  $('quote').hidden = !options.showQuote;
  $('intention').hidden = !options.showTask;
}
function saveAppearance() {
  appearance();
  try {
    localStorage.setItem('focus-desk.tide.appearance', JSON.stringify(options));
  } catch {
    storageError();
  }
}
for (let key of ['frost', 'shade'])
  $(key).oninput = (e) => {
    options[key] = +e.target.value;
    saveAppearance();
  };
for (let key of ['showTask', 'showQuote'])
  $(key).onclick = () => {
    options[key] = !options[key];
    saveAppearance();
  };
appearance();

// 图片以原始文件保存在浏览器本地，显示时只使用对象 URL。
const album = new Promise((resolve, reject) => {
  const request = indexedDB.open('focus-desk.tide', 1);
  request.onupgradeneeded = () => request.result.createObjectStore('wallpaper');
  request.onsuccess = () => resolve(request.result);
  request.onerror = () => reject(request.error);
});
const choices = ['tide', 'stars', 'dunes', 'choose'];
let currentURL = '',
  selection = 0;
function showWallpaper(name, save = true) {
  const custom = name === 'choose' && !!currentURL;
  if (!choices.includes(name) || (name === 'choose' && !custom)) name = 'tide';
  document.body.dataset.scene = name;
  document.body.classList.toggle('hasPhoto', custom);
  for (const id of choices) $(id).setAttribute('aria-pressed', name === id);
  $('shadeLine').hidden = !custom;
  $('chooseLabel').textContent = custom ? '更换照片' : currentURL ? '我的照片' : '选择照片';
  if (save) {
    options.scene = name;
    saveAppearance();
  }
}
async function wallpaper(file, save = false) {
  const id = ++selection,
    url = file ? URL.createObjectURL(file) : '';
  if (url) {
    const test = new Image();
    test.src = url;
    try {
      await test.decode();
    } catch {
      URL.revokeObjectURL(url);
      $('saveStatus').textContent = '无法读取这张照片，请换一张 JPG、PNG 或 WebP 图片。';
      return;
    }
    if (id !== selection) {
      URL.revokeObjectURL(url);
      return;
    }
    photo.src = $('sample').src = url;
  } else {
    photo.removeAttribute('src');
    $('sample').removeAttribute('src');
  }
  if (currentURL) URL.revokeObjectURL(currentURL);
  currentURL = url;
  $('sample').hidden = !url;
  $('choose').querySelector('svg').style.display = url ? 'none' : '';
  $('removePhoto').hidden = !url;
  $('saveStatus').textContent = window.chrome?.webview
    ? '照片仅保存在此预览版的本地数据中。'
    : '自定义照片仅保存在本机浏览器。';
  if (save) {
    if (file) showWallpaper('choose');
    else showWallpaper(options.scene === 'choose' ? 'tide' : options.scene);
  } else showWallpaper(options.scene || 'choose', false);
  if (!save) return;
  try {
    const db = await album;
    if (id !== selection) return;
    const tx = db.transaction('wallpaper', 'readwrite');
    tx.onabort = storageError;
    const store = tx.objectStore('wallpaper');
    if (file) store.put(file, 'photo');
    else store.delete('photo');
  } catch {
    storageError();
  }
}
showWallpaper(options.scene, false);
album
  .then((db) => {
    const get = db.transaction('wallpaper').objectStore('wallpaper').get('photo');
    get.onsuccess = () => {
      if (!selection && get.result) wallpaper(get.result);
    };
    get.onerror = storageError;
  })
  .catch(storageError);
$('choose').onclick = () => {
  if (currentURL && !document.body.classList.contains('hasPhoto')) showWallpaper('choose');
  else picker.click();
};
$('removePhoto').onclick = () => wallpaper(null, true);
picker.onchange = () => {
  const file = picker.files[0];
  picker.value = '';
  if (!file) return;
  if (!/^image\/(jpeg|png|webp|avif)$/.test(file.type)) {
    $('saveStatus').textContent = '请选择 JPG、PNG、WebP 或 AVIF 图片。';
    return;
  }
  wallpaper(file, true);
};
for (const id of ['tide', 'stars', 'dunes']) $(id).onclick = () => showWallpaper(id);
$('defaults').onclick = () => {
  options.frost = 26;
  options.shade = 48;
  showWallpaper('tide');
};

$('first').onclick = () => {
  prefs.close();
  if (locked()) return notice('本轮硬性专注结束后可演示首次设置');
  const draft = structuredClone(cfg);
  let page = 0;
  function step() {
    const group = page === 1 ? catalog : software,
      key = page === 1 ? 'sites' : 'apps';
    function choices() {
      return (
        '<div class="choices">' +
        Object.keys(group)
          .map(
            (k) =>
              '<button data-opt="' +
              k +
              '" class="' +
              (draft[key].includes(k) ? 'current' : '') +
              '">' +
              icon(k) +
              safe(group[k]) +
              '</button>',
          )
          .join('') +
        '</div>'
      );
    }
    const input = (k, label) =>
      '<label>' + label + '<input id="edit' + k + '" value="' + safe(draft[k]) + '"></label>';
    let content = [
      '<p>输入示例目录名称。此预览不会读取本机文件。</p>' + input('folder', '学习文件夹'),
      '<p>选择常用网站，可添加自定义网站。</p>' +
        choices() +
        '<div class="flex"><input id="custom" maxlength="8" placeholder="网站名"><input id="url" placeholder="网址"><button id="addSite" class="soft">添加</button></div>',
      '<div class="flex">' +
        input('quote', '专注语') +
        '</div><div class="flex">' +
        input('phrase', '退出短语') +
        '</div><div class="flex">' +
        ['专注 / 分', '短休 / 分', '长休 / 分', '长休间隔']
          .map(
            (l, i) =>
              '<label>' +
              l +
              '<input type="number" min="1" max="' +
              [180, 60, 120, 12][i] +
              '" value="' +
              draft.mins[i] +
              '"></label>',
          )
          .join('') +
        '</div>',
      '<p>选择要放入软件栏的应用。确认后重新演示专注流程。</p>' +
        choices() +
        '<div class="flex"><input id="appName" placeholder="搜索或输入软件名称" maxlength="16"><button id="addApp" class="soft">手动添加</button></div>',
    ][page];
    dialog(
      ['学习文件夹', '学习网站', '专注设置', '常用软件'][page] +
        '　<small>' +
        (page + 1) +
        ' / 4 · 首配预览</small>',
      content + '<p id="error" style="color:var(--alert)"></p>',
      '<button class="soft" id="prev">' +
        (page ? '上一步' : '取消') +
        '</button>' +
        (page === 3 ? '<button id="skip" class="soft">跳过软件</button>' : '') +
        '<button class="primary" id="next">' +
        (page === 3 ? '预览首页' : '下一步') +
        '</button>',
    );
    for (let b of modal.querySelectorAll('[data-opt]'))
      b.onclick = () => {
        let k = b.dataset.opt;
        if (draft[key].includes(k)) draft[key] = draft[key].filter((v) => v !== k);
        else draft[key].push(k);
        b.classList.toggle('current');
      };
    if (page === 1)
      $('addSite').onclick = () => {
        let name = $('custom').value.trim(),
          url = $('url').value.trim();
        if (!name || !/^([a-z]+:\/\/)?[^ /]+\.[^ /]+/i.test(url))
          return ($('error').textContent = '请填写网站名和有效网址');
        let k = 'web' + ++counter;
        catalog[k] = name;
        draft.sites.push(k);
        step();
      };
    if (page === 3) {
      $('appName').oninput = (e) => {
        for (let b of modal.querySelectorAll('[data-opt]'))
          b.hidden = !b.textContent.toLowerCase().includes(e.target.value.toLowerCase());
      };
      $('addApp').onclick = () => {
        let name = $('appName').value.trim();
        if (!name) return;
        let k = 'app' + ++counter;
        software[k] = name;
        draft.apps.push(k);
        step();
      };
      $('skip').onclick = () => {
        draft.apps = [];
        finish();
      };
    }
    function read() {
      for (let k of ['folder', 'phrase', 'quote']) if ($('edit' + k)) draft[k] = $('edit' + k).value.trim();
      if (page === 2) draft.mins = Array.from(modal.querySelectorAll('input[type=number]'), (b) => +b.value);
    }
    $('prev').onclick = () => {
      read();
      if (!page) return modal.close();
      page--;
      step();
    };
    $('next').onclick = () => {
      read();
      if (
        !draft.folder ||
        (page === 1 && !draft.sites.length) ||
        (page === 2 && (!draft.phrase || draft.mins.some((n) => !n) || modal.querySelector(':invalid')))
      )
        return ($('error').textContent = '请检查目录、选中的网站、退出短语或时间范围');
      if (page === 3) return finish();
      page++;
      step();
    };
  }
  function finish() {
    modal.close();
    cfg = draft;
    elapsed = since = 0;
    desk();
    $('setupBar').hidden = false;
    $('setupBar').innerHTML =
      '<span>首次设置 · 登录学习网站后开始</span><button id="redo">返回向导</button><button class="primary" id="enter">开始专注</button>';
    $('redo').onclick = () => $('first').click();
    $('enter').onclick = () => {
      $('setupBar').hidden = true;
      notice('已进入专注预览 · 不会锁定电脑');
    };
  }
  step();
};
document.addEventListener('keydown', (e) => {
  if (
    modal.open ||
    prefs.open ||
    e.isComposing ||
    e.repeat ||
    e.target.matches('input,textarea,[contenteditable]')
  )
    return;
  if (e.key === 'Escape') popOff();
  if (e.code === 'Space' && !e.target.closest('button:focus-visible') && active === 'home' && !external) {
    e.preventDefault();
    $('playFree').click();
  }
  if (e.ctrlKey && e.shiftKey && e.code === 'KeyS') {
    e.preventDefault();
    $('rail').click();
  }
  if (e.ctrlKey && ['Digit1', 'Digit2', 'Tab'].includes(e.code)) {
    e.preventDefault();
    let order = [...fixed, ...tabs];
    activate(
      order[e.code === 'Tab' ? (order.findIndex((t) => t.id === active) + 1) % order.length : +e.key - 1].id,
    );
  }
});
desk();
let lastMinute = -1;
setInterval(() => {
  const minute = Math.floor(Date.now() / 60000);
  if (minute !== lastMinute || until || since) drawTimers();
  lastMinute = minute;
}, 1000);
