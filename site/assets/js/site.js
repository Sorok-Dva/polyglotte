/* Polyglotte website: language, live release data, hero demo, diagram, tabs, gallery.
   No tracking, no cookies. The only network request is to the public GitHub API. */
(function () {
  'use strict';

  var REPO = 'https://github.com/Sorok-Dva/polyglotte';
  var SITE = 'https://sorok-dva.github.io/polyglotte/';
  var API = 'https://api.github.com/repos/Sorok-Dva/polyglotte/releases?per_page=100';
  var CACHE_KEY = 'polyglotte.releases.v1';
  var LANG_KEY = 'polyglotte.lang';
  var TTL = 10 * 60 * 1000;
  var DASH = '—';

  var FR = window.POLYGLOTTE_FR || {};
  var EN = {};
  var reduceMotion = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;

  var UI = {
    en: {
      split: function (w, m) { return 'Windows ' + w + ', macOS ' + m; },
      released: function (d) { return 'released ' + d; },
      copy: 'Copy', copied: 'Copied', copyFail: 'Select the text to copy it',
      status: {
        translate: 'Discord hears the translation, in your own voice. Your raw voice never reaches the cable.',
        direct: 'Discord hears your real voice, with no delay: for urgent callouts, or to speak the language yourself.',
        mute: 'Discord hears nothing. Press the Mute hotkey again to go back to the previous mode.',
        fallback: 'Your real voice is going out live: Gemini is not responding. A sound in your headset tells you, and Polyglotte switches back to Translate as soon as it recovers.'
      },
      sw: { translate: 'now: Translate', direct: 'now: Direct', mute: 'now: Mute', fallback: 'now: Direct (fallback)' },
      of: function (i, n) { return i + ' of ' + n; }
    },
    fr: {
      split: function (w, m) { return 'Windows ' + w + ', macOS ' + m; },
      released: function (d) { return 'publiée le ' + d; },
      copy: 'Copier', copied: 'Copié', copyFail: 'Sélectionne le texte pour le copier',
      status: {
        translate: 'Discord entend la traduction, avec ta propre voix. Ta voix brute n’atteint jamais le câble.',
        direct: 'Discord entend ta vraie voix, sans délai : pour les annonces urgentes, ou pour parler la langue toi-même.',
        mute: 'Discord n’entend rien. Appuie de nouveau sur le raccourci Muet pour revenir au mode précédent.',
        fallback: 'Ta vraie voix part en direct : Gemini ne répond plus. Un son dans ton casque te prévient, et Polyglotte revient en Traduire dès que ça repart.'
      },
      sw: { translate: 'actif : Traduire', direct: 'actif : Direct', mute: 'actif : Muet', fallback: 'actif : Direct (repli)' },
      of: function (i, n) { return i + ' sur ' + n; }
    }
  };

  var state = { lang: 'en', os: 'both', data: null, counted: false };

  function $(sel, root) { return (root || document).querySelector(sel); }
  function $$(sel, root) { return Array.prototype.slice.call((root || document).querySelectorAll(sel)); }
  function ui() { return UI[state.lang] || UI.en; }

  function storageGet(key) { try { return window.localStorage.getItem(key); } catch (e) { return null; } }
  function storageSet(key, value) { try { window.localStorage.setItem(key, value); } catch (e) { /* private mode, blocked storage */ } }

  /* ---------------- Language ---------------- */

  function isSvg(el) { return el.namespaceURI === 'http://www.w3.org/2000/svg'; }

  function parseAttrSpec(spec) {
    return spec.split(',').map(function (pair) {
      var i = pair.indexOf(':');
      return { attr: pair.slice(0, i).trim(), key: pair.slice(i + 1).trim() };
    });
  }

  function captureEnglish() {
    $$('[data-i18n]').forEach(function (el) {
      var key = el.getAttribute('data-i18n');
      if (!(key in EN)) EN[key] = (isSvg(el) || el.tagName === 'TITLE') ? el.textContent : el.innerHTML;
    });
    $$('[data-i18n-attr]').forEach(function (el) {
      parseAttrSpec(el.getAttribute('data-i18n-attr')).forEach(function (p) {
        if (!(p.key in EN)) EN[p.key] = el.getAttribute(p.attr);
      });
    });
  }

  function pickLang() {
    var q = null;
    try { q = new URLSearchParams(window.location.search).get('lang'); } catch (e) { /* old browser */ }
    if (q === 'fr' || q === 'en') return q;
    var saved = storageGet(LANG_KEY);
    if (saved === 'fr' || saved === 'en') return saved;
    var nav = (navigator.languages && navigator.languages[0]) || navigator.language || 'en';
    return /^fr\b/i.test(nav) ? 'fr' : 'en';
  }

  function applyLang(lang) {
    state.lang = lang;
    var dict = lang === 'fr' ? FR : EN;
    document.documentElement.lang = lang;
    var canonical = document.querySelector('link[rel="canonical"]');
    if (canonical) canonical.href = SITE + (lang === 'fr' ? '?lang=fr' : '');
    $$('[data-i18n]').forEach(function (el) {
      var key = el.getAttribute('data-i18n');
      var value = dict[key];
      if (value == null) value = EN[key];
      if (value == null) return;
      if (el.tagName === 'TITLE') document.title = value;
      else if (isSvg(el)) el.textContent = value;
      else el.innerHTML = value;
    });
    $$('[data-i18n-attr]').forEach(function (el) {
      parseAttrSpec(el.getAttribute('data-i18n-attr')).forEach(function (p) {
        var value = dict[p.key];
        if (value == null) value = EN[p.key];
        if (value != null) el.setAttribute(p.attr, value);
      });
    });
    $$('.lang [data-lang]').forEach(function (b) {
      b.setAttribute('aria-pressed', String(b.getAttribute('data-lang') === lang));
    });
    renderStats();
    updateFlow();
    applyHotkeys();
    $$('.copy').forEach(function (b) { b.classList.remove('done'); });
    demoStart();
    if (lightbox.dialog && lightbox.dialog.open) lightbox.fill();
  }

  function setLang(lang) {
    storageSet(LANG_KEY, lang);
    try {
      var url = new URL(window.location.href);
      url.searchParams.set('lang', lang);
      window.history.replaceState(null, '', url.pathname + url.search + url.hash);
    } catch (e) { /* ignore */ }
    applyLang(lang);
  }

  /* ---------------- OS and downloads ---------------- */

  function detectOS() {
    var ua = navigator.userAgent || '';
    var platform = (navigator.userAgentData && navigator.userAgentData.platform) || navigator.platform || '';
    if (/android|iphone|ipad|ipod|mobile/i.test(ua)) return 'both';
    if (/win/i.test(platform) || /windows nt/i.test(ua)) return 'win';
    if (/mac/i.test(platform) || /macintosh|mac os x/i.test(ua)) {
      return navigator.maxTouchPoints > 1 ? 'both' : 'mac'; // iPadOS reports itself as a Mac
    }
    return 'both';
  }

  function isRepoUrl(u) {
    return typeof u === 'string' && u.indexOf(REPO + '/') === 0 && !/[\s"'<>]/.test(u);
  }

  function summarize(list) {
    var out = { total: 0, win: 0, mac: 0, version: null, date: null, url: null, winUrl: null, macUrl: null };
    var latest = null;
    list.forEach(function (r) {
      if (!r || r.draft) return;
      (r.assets || []).forEach(function (a) {
        if (!a || !/\.zip$/i.test(a.name || '')) return;
        var n = Number(a.download_count) || 0;
        out.total += n;
        if (/win/i.test(a.name)) out.win += n;
        else if (/mac/i.test(a.name)) out.mac += n;
      });
      if (!r.prerelease && r.published_at && (!latest || Date.parse(r.published_at) > Date.parse(latest.published_at))) latest = r;
    });
    if (latest) {
      out.version = String(latest.tag_name || '').replace(/^v/i, '') || null;
      out.date = latest.published_at;
      out.url = isRepoUrl(latest.html_url) ? latest.html_url : null;
      (latest.assets || []).forEach(function (a) {
        if (!a || !/\.zip$/i.test(a.name || '') || !isRepoUrl(a.browser_download_url)) return;
        if (/win/i.test(a.name)) out.winUrl = a.browser_download_url;
        else if (/mac/i.test(a.name)) out.macUrl = a.browser_download_url;
      });
    }
    return out;
  }

  function fmtNumber(n) {
    try { return new Intl.NumberFormat(state.lang === 'fr' ? 'fr-FR' : 'en-US').format(n); } catch (e) { return String(n); }
  }

  function fmtDate(iso) {
    try {
      return new Intl.DateTimeFormat(state.lang === 'fr' ? 'fr-FR' : 'en-GB', { day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(iso));
    } catch (e) { return ''; }
  }

  function applyLinks(d) {
    if (d.winUrl) { $('#dl-win').href = d.winUrl; $$('.dl-win-link').forEach(function (a) { a.href = d.winUrl; }); }
    if (d.macUrl) { $('#dl-mac').href = d.macUrl; $$('.dl-mac-link').forEach(function (a) { a.href = d.macUrl; }); }
    if (d.url) $('#stat-version').href = d.url;
  }

  function renderStats() {
    var d = state.data;
    var version = $('#stat-version'), date = $('#stat-date'), count = $('#stat-downloads'), split = $('#stat-split');
    if (!version) return;
    if (d === 'error' || !d) {
      if (d === 'error') { version.textContent = DASH; count.textContent = DASH; date.textContent = ''; split.textContent = ''; }
      return;
    }
    version.textContent = d.version ? d.version : DASH;
    date.textContent = d.date ? ui().released(fmtDate(d.date)) : '';
    if (state.counted) count.textContent = fmtNumber(d.total);
    split.textContent = '';
    if (d.total > 0) {
      var bar = document.createElement('span');
      bar.className = 'split';
      bar.setAttribute('aria-hidden', 'true');
      var w = document.createElement('i'); w.className = 's-win'; w.style.width = (100 * d.win / d.total) + '%';
      var m = document.createElement('i'); m.className = 's-mac'; m.style.width = (100 * d.mac / d.total) + '%';
      bar.appendChild(w); bar.appendChild(m);
      split.appendChild(bar);
      split.appendChild(document.createTextNode(' ' + ui().split(fmtNumber(d.win), fmtNumber(d.mac))));
    }
  }

  function countUp(target) {
    var el = $('#stat-downloads');
    state.counted = true;
    if (reduceMotion || target < 2 || !window.requestAnimationFrame) { el.textContent = fmtNumber(target); return; }
    var start = null, duration = Math.min(1600, 700 + target * 2);
    el.setAttribute('aria-busy', 'true');
    function frame(ts) {
      if (start === null) start = ts;
      var p = Math.min(1, (ts - start) / duration);
      var eased = 1 - Math.pow(1 - p, 3);
      el.textContent = fmtNumber(Math.round(target * eased));
      if (p < 1) window.requestAnimationFrame(frame);
      else el.removeAttribute('aria-busy');
    }
    window.requestAnimationFrame(frame);
    // Frames can stall (background tab, some headless renderers): the real figure always lands.
    setTimeout(function () { el.textContent = fmtNumber(target); el.removeAttribute('aria-busy'); }, duration + 150);
  }

  function showData(d, animate) {
    state.data = d;
    applyLinks(d);
    renderStats();
    if (animate) countUp(d.total);
    else { state.counted = true; $('#stat-downloads').textContent = fmtNumber(d.total); }
  }

  function loadReleases() {
    var cached = null;
    try { cached = JSON.parse(storageGet(CACHE_KEY) || 'null'); } catch (e) { cached = null; }
    var fresh = cached && cached.d && typeof cached.t === 'number' && Date.now() - cached.t < TTL;
    if (fresh) { showData(cached.d, false); return; } // animate only on a fresh fetch
    if (!window.fetch) { state.data = 'error'; renderStats(); return; }

    var ctrl = window.AbortController ? new AbortController() : null;
    var timer = setTimeout(function () { if (ctrl) ctrl.abort(); }, 8000);
    window.fetch(API, { credentials: 'omit', referrerPolicy: 'no-referrer', signal: ctrl ? ctrl.signal : undefined })
      .then(function (r) { if (!r.ok) throw new Error('HTTP ' + r.status); return r.json(); })
      .then(function (list) {
        if (!Array.isArray(list)) throw new Error('Unexpected payload');
        var d = summarize(list);
        storageSet(CACHE_KEY, JSON.stringify({ t: Date.now(), d: d }));
        showData(d, true);
      })
      .catch(function () {
        if (cached && cached.d) showData(cached.d, false); // older real figures beat no figures
        else { state.data = 'error'; renderStats(); }
      })
      .then(function () { clearTimeout(timer); });
  }

  /* ---------------- Hero demo ---------------- */

  var demo = { timers: [], observer: null, started: false };

  function demoClear() {
    demo.timers.forEach(clearTimeout);
    demo.timers = [];
  }

  function demoStart() {
    var list = $('#demo-lines');
    var replay = $('#demo-replay');
    if (!list) return;
    demoClear();
    list.classList.remove('is-anim', 'is-done');
    if (reduceMotion) { if (replay) replay.hidden = true; return; }
    if (!demo.started) return; // waits until the window scrolls into view

    var lines = $$('.line', list);
    lines.forEach(function (li) {
      li.classList.remove('shown');
      var tx = $('.tx', li);
      var words = tx.textContent.trim().split(/[ \t\r\n]+/);
      tx.textContent = '';
      words.forEach(function (word, i) {
        var s = document.createElement('span');
        s.className = 'w';
        s.textContent = word + (i < words.length - 1 ? ' ' : '');
        tx.appendChild(s);
      });
    });
    list.classList.add('is-anim');
    if (replay) replay.hidden = true;

    var t = 250, caret = null;
    function at(delay, fn) { demo.timers.push(setTimeout(fn, delay)); }
    lines.forEach(function (li) {
      at(t, function () { li.classList.add('shown'); });
      t += 900; // the interpreter needs a bit of meaning before it speaks
      $$('.w', li).forEach(function (w, j) {
        at(t, function () {
          if (caret) caret.classList.remove('caret');
          w.classList.add('on', 'caret');
          caret = w;
        });
        t += 85 + (j % 4 === 3 ? 70 : 0);
      });
      t += 550;
    });
    at(t, function () {
      if (caret) caret.classList.remove('caret');
      list.classList.remove('is-anim');
      list.classList.add('is-done');
      if (replay) replay.hidden = false;
    });
  }

  function demoInit() {
    var list = $('#demo-lines');
    if (!list || reduceMotion) return;
    var replay = $('#demo-replay');
    if (replay) replay.addEventListener('click', function () { demoStart(); });
    if (!('IntersectionObserver' in window)) { demo.started = true; demoStart(); return; }
    demo.observer = new IntersectionObserver(function (entries) {
      if (entries.some(function (e) { return e.isIntersecting; })) {
        demo.observer.disconnect();
        demo.started = true;
        demoStart();
      }
    }, { threshold: 0.35 });
    demo.observer.observe(list);
  }

  /* ---------------- Diagram ---------------- */

  function updateFlow() {
    var flow = $('#flow');
    if (!flow) return;
    var checked = $('input[name="mode"]:checked', flow);
    var mode = checked ? checked.value : 'translate';
    var fail = !!($('#flow-fail') && $('#flow-fail').checked);
    var fallback = fail && mode === 'translate';
    var eff = fallback ? 'direct' : mode;
    flow.setAttribute('data-mode', mode);
    flow.setAttribute('data-eff', eff);
    flow.setAttribute('data-fallback', String(fail));
    $$('.seg-opt', flow).forEach(function (l) {
      var input = $('input', l);
      l.classList.toggle('on', !!(input && input.checked));
    });
    var status = $('#flow-status');
    if (status) status.textContent = ui().status[fallback ? 'fallback' : eff];
    $$('.sw-state', flow).forEach(function (t) { t.textContent = ui().sw[fallback ? 'fallback' : mode]; });
  }

  function flowInit() {
    var flow = $('#flow');
    if (!flow) return;
    var controls = $('#flow-controls');
    if (controls) controls.hidden = false;
    $$('input[name="mode"]', flow).forEach(function (r) {
      r.addEventListener('change', updateFlow);
      r.addEventListener('focus', function () { r.parentNode.classList.add('focus'); });
      r.addEventListener('blur', function () { r.parentNode.classList.remove('focus'); });
    });
    var fail = $('#flow-fail');
    if (fail) fail.addEventListener('change', updateFlow);
    updateFlow();
  }

  function applyHotkeys() {
    var mod = state.os === 'mac' ? 'Ctrl+Option+' : 'Ctrl+Alt+';
    $$('.hk-direct').forEach(function (e) { e.textContent = mod + 'D'; });
    $$('.hk-mute').forEach(function (e) { e.textContent = mod + 'M'; });
  }

  /* ---------------- Install tabs ---------------- */

  function tabsInit(os) {
    var root = $('#os-tabs');
    if (!root) return;
    var tablist = $('[role="tablist"]', root);
    var tabs = $$('[role="tab"]', root);
    function select(tab, focus) {
      tabs.forEach(function (t) {
        var on = t === tab;
        t.setAttribute('aria-selected', String(on));
        t.tabIndex = on ? 0 : -1;
        var panel = document.getElementById(t.getAttribute('aria-controls'));
        if (panel) panel.hidden = !on;
      });
      if (focus) tab.focus();
    }
    tabs.forEach(function (t, i) {
      t.addEventListener('click', function () { select(t, false); });
      t.addEventListener('keydown', function (e) {
        var next = null;
        if (e.key === 'ArrowRight' || e.key === 'ArrowDown') next = tabs[(i + 1) % tabs.length];
        else if (e.key === 'ArrowLeft' || e.key === 'ArrowUp') next = tabs[(i - 1 + tabs.length) % tabs.length];
        else if (e.key === 'Home') next = tabs[0];
        else if (e.key === 'End') next = tabs[tabs.length - 1];
        if (next) { e.preventDefault(); select(next, true); }
      });
    });
    tablist.hidden = false;
    root.classList.add('is-tabbed');
    select(os === 'mac' ? $('#tab-mac') : $('#tab-win'), false);

    // Links to a platform-specific anchor open the right tab.
    $$('a[href="#install"]').forEach(function (a) {
      a.addEventListener('click', function () { select(state.os === 'mac' ? $('#tab-mac') : $('#tab-win'), false); });
    });
  }

  /* ---------------- Gallery lightbox ---------------- */

  var lightbox = {
    dialog: null, index: 0, shots: [], opener: null,
    fill: function () {
      var btn = lightbox.shots[lightbox.index];
      var img = $('img', btn);
      var cap = btn.parentNode.querySelector('figcaption');
      var big = $('#lb-img');
      big.src = img.currentSrc || img.src;
      big.alt = img.alt;
      big.width = img.getAttribute('width');
      big.height = img.getAttribute('height');
      $('#lb-cap').textContent = (cap ? cap.textContent : '') + ' (' + ui().of(lightbox.index + 1, lightbox.shots.length) + ')';
    },
    go: function (step) {
      lightbox.index = (lightbox.index + step + lightbox.shots.length) % lightbox.shots.length;
      lightbox.fill();
    }
  };

  function lightboxInit() {
    var dialog = $('#lightbox');
    lightbox.shots = $$('#gallery .shot');
    if (!dialog || typeof dialog.showModal !== 'function') {
      lightbox.shots.forEach(function (b) {
        b.addEventListener('click', function () { window.open($('img', b).currentSrc || $('img', b).src, '_blank', 'noopener'); });
      });
      return;
    }
    lightbox.dialog = dialog;
    lightbox.shots.forEach(function (b, i) {
      b.addEventListener('click', function () {
        lightbox.index = i;
        lightbox.opener = b;
        lightbox.fill();
        dialog.showModal();
        $('#lb-close').focus();
      });
    });
    $('#lb-prev').addEventListener('click', function () { lightbox.go(-1); });
    $('#lb-next').addEventListener('click', function () { lightbox.go(1); });
    $('#lb-close').addEventListener('click', function () { dialog.close(); });
    dialog.addEventListener('keydown', function (e) {
      if (e.key === 'ArrowRight') { e.preventDefault(); lightbox.go(1); }
      else if (e.key === 'ArrowLeft') { e.preventDefault(); lightbox.go(-1); }
    });
    dialog.addEventListener('click', function (e) { if (e.target === dialog) dialog.close(); });
    dialog.addEventListener('close', function () { if (lightbox.opener) lightbox.opener.focus(); });
  }

  /* ---------------- Copy buttons ---------------- */

  function copyInit() {
    $$('.copy').forEach(function (b) {
      b.addEventListener('click', function () {
        var text = b.getAttribute('data-copy') || '';
        function done(ok) {
          b.textContent = ok ? ui().copied : ui().copyFail;
          b.classList.toggle('done', ok);
          setTimeout(function () { b.textContent = ui().copy; b.classList.remove('done'); }, 1800);
        }
        if (navigator.clipboard && navigator.clipboard.writeText) {
          navigator.clipboard.writeText(text).then(function () { done(true); }, function () { done(false); });
        } else done(false);
      });
    });
  }

  /* ---------------- Start ---------------- */

  function init() {
    captureEnglish();
    state.os = detectOS();
    var get = $('#download');
    if (get) get.setAttribute('data-os', state.os);

    $$('.lang [data-lang]').forEach(function (b) {
      b.addEventListener('click', function () { setLang(b.getAttribute('data-lang')); });
    });

    flowInit();
    tabsInit(state.os);
    lightboxInit();
    copyInit();
    demoInit();
    applyLang(pickLang());
    loadReleases();
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();
  // Demo video: a local poster until the visitor presses play, then the youtube-nocookie player.
  (function () {
    var link = document.getElementById('demo-video');
    if (!link) return;
    link.addEventListener('click', function (e) {
      if (e.ctrlKey || e.metaKey || e.shiftKey || e.button !== 0) return;
      e.preventDefault();
      var lang = state.lang === 'fr' ? 'fr' : 'en';
      var f = document.createElement('iframe');
      f.src = 'https://www.youtube-nocookie.com/embed/' + link.getAttribute('data-yt') +
        '?autoplay=1&rel=0&hl=' + lang + '&cc_lang_pref=' + lang + (lang === 'fr' ? '&cc_load_policy=1' : '');
      f.title = lang === 'fr' ? 'Vidéo de démonstration de Polyglotte' : 'Polyglotte demo video';
      f.allow = 'autoplay; encrypted-media; picture-in-picture; fullscreen';
      f.allowFullscreen = true;
      f.referrerPolicy = 'strict-origin-when-cross-origin';
      f.className = 'yt-frame';
      link.replaceWith(f);
      f.focus();
    });
  })();
})();
