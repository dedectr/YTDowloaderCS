'use strict';

/* ---------- Helpers ---------- */
const $ = (selector, root = document) => root.querySelector(selector);
const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];

let API_BASE = '';

const MEDIA_EXTENSIONS = {
  // .mp4 aparece na pasta de áudio em downloads antigos (stream m4a).
  audio: new Set(['mp3', 'm4a', 'mp4', 'aac', 'opus', 'ogg', 'wav', 'flac', 'webm']),
  video: new Set(['mp4', 'mkv', 'mov', 'webm'])
};

const ICONS = {
  play: '<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M8 5.5v13l11-6.5-11-6.5Z"/></svg>',
  open: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M14 4h6v6"/><path d="M20 4 10 14"/><path d="M19 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1h5"/></svg>',
  retry: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M20 11a8 8 0 1 0-2.3 6.3"/><path d="M20 4v7h-7"/></svg>',
  music: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M9 18V5l12-2v13"/><circle cx="6" cy="18" r="3"/><circle cx="18" cy="16" r="3"/></svg>',
  video: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="3" y="6" width="13" height="12" rx="2"/><path d="m16 10 5-3v10l-5-3"/></svg>',
  folder: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M4 7a2 2 0 0 1 2-2h3l2 2h7a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V7Z"/></svg>',
  link: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M10 13a5 5 0 0 0 7.5.5l2-2a5 5 0 0 0-7-7l-1.2 1.2"/><path d="M14 11a5 5 0 0 0-7.5-.5l-2 2a5 5 0 0 0 7 7l1.2-1.2"/></svg>'
};

const state = {
  api: { online: false, ffmpeg: false },
  kind: 'audio',
  tab: 'download',
  filter: 'all',
  search: '',
  items: [],
  jobs: [],
  recent: loadRecent(),
  clearedAt: Number(localStorage.getItem('bm.clearedAt') || 0),
  preview: null
};

const previewCache = new Map();
let previewTimer = null;
let previewRequest = 0;
let libraryRequest = 0;
let pollTimer = null;

/* ---------- Bootstrap ---------- */
document.addEventListener('DOMContentLoaded', init);

async function init() {
  applyTheme(localStorage.getItem('bm.theme') || 'dark');
  bindEvents();

  const initialTab = location.hash.replace('#', '') === 'library' ? 'library' : 'download';
  setTab(initialTab, false, false);
  renderRecent();
  setKind(state.kind);
  updateDownloadMode();

  await checkApi();
  await refreshLibrary();

  if (state.api.online) {
    await loadJobs();
  }

  // Se o backend for iniciado depois, o painel conecta sozinho.
  setInterval(async () => {
    if (state.api.online) return;
    const online = await checkApi();
    if (online) {
      await loadJobs();
      await refreshLibrary();
    }
  }, 15000);
}

/* ---------- Events ---------- */
function bindEvents() {
  $$('.tab').forEach((tab) => {
    tab.addEventListener('click', () => setTab(tab.dataset.tab));
  });

  $$('.seg').forEach((button) => {
    button.addEventListener('click', () => setKind(button.dataset.kind));
  });

  $$('.chip').forEach((chip) => {
    chip.addEventListener('click', () => {
      state.filter = chip.dataset.filter;
      $$('.chip').forEach((item) => item.classList.toggle('is-active', item === chip));
      renderLibrary();
    });
  });

  const form = $('#downloadForm');
  const input = $('#urlInput');

  form.addEventListener('submit', handleSubmit);
  input.addEventListener('input', schedulePreview);
  input.addEventListener('paste', () => setTimeout(schedulePreview, 10));
  $('#pasteBtn').addEventListener('click', pasteFromClipboard);
  $('#copyCommandBtn').addEventListener('click', copyCommand);
  $('#copyServeCommand').addEventListener('click', async () => {
    const copied = await copyText('dotnet run --project src -- serve');
    toast(
      copied ? 'Comando copiado. Cole no terminal.' : 'Não foi possível copiar o comando.',
      copied ? 'success' : 'error'
    );
  });

  $('#themeToggle').addEventListener('click', () => {
    applyTheme(document.documentElement.dataset.theme === 'light' ? 'dark' : 'light');
  });

  $('#searchInput').addEventListener('input', (event) => {
    state.search = event.target.value;
    renderLibrary();
  });

  $('#refreshLibrary').addEventListener('click', refreshLibrary);
  $('#historyList').addEventListener('click', useRecent);
  $('#jobsList').addEventListener('click', handleJobAction);
  $('#libraryList').addEventListener('click', handleLibraryAction);
  $('#clearJobs').addEventListener('click', clearJobs);
  $('#closePlayer').addEventListener('click', closePlayer);
  $('#closeVideo').addEventListener('click', closeVideo);
  $('#videoModal').addEventListener('cancel', (event) => {
    event.preventDefault();
    closeVideo();
  });
  $('#videoModal').addEventListener('click', (event) => {
    if (event.target === $('#videoModal')) closeVideo();
  });

  document.addEventListener('error', (event) => {
    if (event.target instanceof HTMLImageElement) event.target.style.visibility = 'hidden';
  }, true);

  window.addEventListener('hashchange', () => {
    const tab = location.hash.replace('#', '') === 'library' ? 'library' : 'download';
    setTab(tab, false);
  });

  document.addEventListener('visibilitychange', () => {
    if (document.hidden) {
      stopPolling();
    } else if (state.api.online) {
      loadJobs();
    }
  });
}

/* ---------- Navigation ---------- */
function setTab(tab, updateHash = true, refresh = true) {
  state.tab = tab === 'library' ? 'library' : 'download';

  $$('.tab').forEach((button) => {
    const active = button.dataset.tab === state.tab;
    button.classList.toggle('is-active', active);
    button.setAttribute('aria-selected', String(active));
  });

  $('#view-download').hidden = state.tab !== 'download';
  $('#view-library').hidden = state.tab !== 'library';

  if (updateHash) {
    history.replaceState(null, '', `#${state.tab}`);
  }

  if (state.tab === 'library' && refresh) refreshLibrary();
  window.scrollTo({ top: 0, behavior: 'smooth' });
}

function setKind(kind) {
  state.kind = kind === 'video' ? 'video' : 'audio';
  $$('.seg').forEach((button) => {
    const active = button.dataset.kind === state.kind;
    button.classList.toggle('is-active', active);
    button.setAttribute('aria-checked', String(active));
  });
  updateCommandPreview();
}

/* ---------- API ---------- */
async function checkApi() {
  const candidates = apiCandidates();
  let connected = false;

  for (const base of candidates) {
    try {
      const response = await fetchWithTimeout(`${base}/api/health`, { cache: 'no-store' }, 2500);
      if (!response.ok) continue;

      const data = await response.json();
      API_BASE = base === location.origin ? '' : base;
      state.api = { online: true, ffmpeg: Boolean(data.ffmpeg) };
      connected = true;
      break;
    } catch {
      // tenta o próximo endereço
    }
  }

  if (!connected)
    state.api = { online: false, ffmpeg: false };

  renderApiStatus();
  updateDownloadMode();
  return state.api.online;
}

function apiCandidates() {
  const candidates = [];
  const override = new URLSearchParams(location.search).get('api');

  if (override) {
    candidates.push(
      /^https?:\/\//i.test(override)
        ? override.replace(/\/$/, '')
        : `http://${location.hostname || 'localhost'}:${override}`
    );
  }

  if (location.protocol !== 'file:')
    candidates.push(location.origin);

  const fallback = `http://${location.hostname || 'localhost'}:5080`;
  if (!candidates.includes(fallback))
    candidates.push(fallback);

  return candidates;
}

function renderApiStatus() {
  const status = $('#apiStatus');
  const label = $('.status-label', status);
  const online = state.api.online;

  status.classList.toggle('is-online', online);
  status.classList.toggle('is-offline', !online);
  label.textContent = online ? 'conectado' : 'offline';

  status.title = online
    ? `Backend conectado${state.api.ffmpeg ? ' • ffmpeg disponível' : ' • sem ffmpeg (vídeos em stream combinado)'}`
    : 'Backend .NET desligado. Rode: dotnet run --project src -- serve';

  $('#apiBanner').hidden = online;
}

function updateDownloadMode() {
  const online = state.api.online;
  const button = $('#downloadBtn');
  const label = $('span', button);

  label.textContent = online ? 'Baixar agora' : 'Copiar comando';
  $('#offlineHint').hidden = online;
}

async function loadJobs() {
  if (!state.api.online) {
    state.jobs = [];
    renderJobs();
    stopPolling();
    return;
  }

  try {
    const response = await fetchWithTimeout(apiUrl('/api/jobs'), { cache: 'no-store' }, 5000);
    if (!response.ok) throw new Error('jobs');

    const previous = state.jobs.some(isJobActive);
    state.jobs = await response.json();
    renderJobs();

    if (previous && !state.jobs.some(isJobActive)) {
      refreshLibrary();
    }

    if (state.jobs.some(isJobActive)) ensurePolling();
    else stopPolling();
  } catch {
    stopPolling();
  }
}

async function startDownload(url, kind) {
  const response = await fetchWithTimeout(
    apiUrl('/api/download'),
    {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ url, kind })
    },
    15000
  );

  if (!response.ok) {
    let message = 'Não foi possível iniciar o download.';
    try {
      const data = await response.json();
      if (data.error) message = data.error;
    } catch {
      // resposta sem JSON
    }
    throw new Error(message);
  }

  return response.json();
}

function ensurePolling() {
  if (pollTimer || !state.api.online) return;
  pollTimer = setInterval(loadJobs, 1200);
}

function stopPolling() {
  if (!pollTimer) return;
  clearInterval(pollTimer);
  pollTimer = null;
}

/* ---------- Download form ---------- */
function schedulePreview() {
  clearTimeout(previewTimer);
  updateCommandPreview();
  previewTimer = setTimeout(updatePreview, 320);
}

async function updatePreview() {
  const value = $('#urlInput').value.trim();
  const id = extractVideoId(value);
  const preview = $('#preview');

  updateCommandPreview();

  if (!id) {
    preview.hidden = true;
    state.preview = null;
    return;
  }

  preview.hidden = false;
  const token = ++previewRequest;

  $('#previewThumb').style.visibility = 'visible';
  $('#previewThumb').src = `https://i.ytimg.com/vi/${id}/hqdefault.jpg`;
  $('#previewThumb').alt = '';
  $('#previewId').textContent = id;

  const cached = previewCache.get(id);
  if (cached) {
    applyPreview(cached);
    return;
  }

  $('#previewTitle').textContent = 'Buscando título...';
  $('#previewAuthor').textContent = '—';

  const info = await fetchOEmbed(id);
  if (token !== previewRequest) return;

  previewCache.set(id, info);
  applyPreview(info);
}

function applyPreview(info) {
  state.preview = info;
  $('#previewTitle').textContent = info.title;
  $('#previewAuthor').textContent = info.author;
  $('#previewThumb').src = info.thumbnail;
  $('#previewThumb').style.visibility = 'visible';
}

async function fetchOEmbed(id) {
  const fallback = {
    id,
    title: `Vídeo ${id}`,
    author: 'YouTube',
    thumbnail: `https://i.ytimg.com/vi/${id}/hqdefault.jpg`
  };

  try {
    const endpoint = `https://noembed.com/embed?url=${encodeURIComponent(`https://www.youtube.com/watch?v=${id}`)}`;
    const response = await fetchWithTimeout(endpoint, { cache: 'force-cache' }, 5000);
    if (!response.ok) throw new Error('oembed');

    const data = await response.json();
    if (data.error) throw new Error('oembed');

    return {
      id,
      title: data.title || fallback.title,
      author: data.author_name || fallback.author,
      thumbnail: data.thumbnail_url || fallback.thumbnail
    };
  } catch {
    return fallback;
  }
}

async function handleSubmit(event) {
  event.preventDefault();

  const input = $('#urlInput');
  const value = input.value.trim();
  const id = extractVideoId(value);

  if (!id) {
    toast('Cole um link válido do YouTube.', 'error');
    input.focus();
    return;
  }

  addRecent(value, state.preview?.id === id ? state.preview.title : null);

  if (!state.api.online) {
    await copyCommand();
    toast('Backend offline: comando copiado para o terminal.', 'warning');
    return;
  }

  setLoading(true);

  try {
    const job = await startDownload(value, state.kind);
    upsertJob(job);
    ensurePolling();

    input.value = '';
    $('#preview').hidden = true;
    state.preview = null;
    updateCommandPreview();
    toast('Download adicionado à fila.', 'success');
  } catch (error) {
    toast(error.message || 'Falha ao iniciar o download.', 'error');
  } finally {
    setLoading(false);
  }
}

function setLoading(loading) {
  const button = $('#downloadBtn');
  button.disabled = loading;
  button.classList.toggle('is-loading', loading);
  $('span', button).textContent = loading
    ? 'Enviando...'
    : state.api.online
      ? 'Baixar agora'
      : 'Copiar comando';
}

async function retryJob(url, kind) {
  if (!state.api.online) {
    toast('Backend offline.', 'error');
    return;
  }

  try {
    const job = await startDownload(url, kind);
    upsertJob(job);
    ensurePolling();
    toast('Download reiniciado.', 'success');
  } catch (error) {
    toast(error.message || 'Não foi possível reiniciar.', 'error');
  }
}

function upsertJob(job) {
  const index = state.jobs.findIndex((item) => item.id === job.id);
  if (index >= 0) state.jobs[index] = job;
  else state.jobs.unshift(job);

  renderJobs();
}

function isJobActive(job) {
  return job.status === 'queued' || job.status === 'downloading';
}

/* ---------- Jobs UI ---------- */
function renderJobs() {
  const list = $('#jobsList');
  const section = $('#jobsSection');
  const visible = state.jobs
    .filter((job) => isJobActive(job) || new Date(job.createdAt).getTime() > state.clearedAt)
    .sort((a, b) => new Date(b.createdAt) - new Date(a.createdAt));

  section.hidden = visible.length === 0;

  if (visible.length === 0) {
    list.innerHTML = '';
    return;
  }

  list.innerHTML = visible.map(jobCard).join('');
}

function jobCard(job) {
  const active = isJobActive(job);
  const completed = job.status === 'completed';
  const failed = job.status === 'failed';
  const progress = completed ? 100 : Math.max(0, Math.min(100, Number(job.progress) || 0));
  const title = job.title || (active ? 'Preparando download...' : 'Download');
  const subtitle = job.author || job.url;
  const statusClass = completed ? 'is-completed' : failed ? 'is-failed' : '';
  const kindLabel = job.kind === 'video' ? 'vídeo' : 'áudio';
  const fileUrl = job.fileUrl ? apiUrl(job.fileUrl) : '';
  const stage = failed
    ? 'Falhou'
    : completed
      ? formatBytes(job.sizeBytes) || 'Concluído'
      : job.stage || 'Na fila';

  const thumb = job.thumbnailUrl
    ? `<img src="${esc(job.thumbnailUrl)}" alt="" loading="lazy">`
    : `<span class="job-thumb-fallback">${ICONS.music}</span>`;

  const actions = completed
    ? `${fileUrl
        ? `<button class="icon-btn" type="button" data-play-url="${esc(fileUrl)}" data-kind="${esc(job.kind)}" data-name="${esc(job.fileName || title)}" title="Reproduzir">${ICONS.play}</button>
           <a class="icon-btn" href="${esc(fileUrl)}" target="_blank" rel="noopener" title="Abrir arquivo">${ICONS.open}</a>`
        : ''}`
    : failed
      ? `<button class="icon-btn" type="button" data-retry="${esc(job.url)}" data-retry-kind="${esc(job.kind)}" title="Tentar de novo">${ICONS.retry}</button>`
      : '';

  return `
    <article class="job ${statusClass}">
      <div class="job-thumb">${thumb}</div>
      <div class="job-body">
        <div class="job-top">
          <span class="job-title" title="${esc(title)}">${esc(title)}</span>
          <span class="job-kind">${kindLabel}</span>
        </div>
        <p class="job-sub" title="${esc(subtitle)}">${esc(subtitle)}</p>
        <div class="progress" role="progressbar" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${Math.round(progress)}"><i style="width:${progress}%"></i></div>
        <div class="job-foot">
          <span>${esc(stage)}</span>
          <span>${completed ? '100%' : `${Math.round(progress)}%`}</span>
        </div>
        ${failed && job.error ? `<p class="job-error">${esc(job.error)}</p>` : ''}
      </div>
      <div class="job-actions">${actions}</div>
    </article>`;
}

function handleJobAction(event) {
  const play = event.target.closest('[data-play-url]');
  if (play) {
    playFile(play.dataset.kind, play.dataset.name, play.dataset.playUrl);
    return;
  }

  const retry = event.target.closest('[data-retry]');
  if (retry) {
    retryJob(retry.dataset.retry, retry.dataset.retryKind);
  }
}

function clearJobs() {
  state.clearedAt = Date.now();
  localStorage.setItem('bm.clearedAt', String(state.clearedAt));
  renderJobs();
}

/* ---------- Library ---------- */
async function refreshLibrary() {
  const token = ++libraryRequest;
  const button = $('#refreshLibrary');
  button.classList.add('is-loading');

  let items = [];

  if (state.api.online) {
    try {
      const response = await fetchWithTimeout(apiUrl('/api/library'), { cache: 'no-store' }, 5000);
      if (!response.ok) throw new Error('library');

      const data = await response.json();
      items = data.map((item) => ({
        ...item,
        url: apiUrl(item.url)
      }));
    } catch {
      items = await scanStaticLibrary();
    }
  } else {
    items = await scanStaticLibrary();
  }

  // Ignora respostas antigas se outra atualização começou enquanto esta rodava.
  if (token !== libraryRequest) return;

  state.items = items;
  renderLibrary();
  button.classList.remove('is-loading');
}

async function scanStaticLibrary() {
  const directories = [
    { kind: 'audio', url: new URL('../downloads/audio/', location.href).href },
    { kind: 'video', url: new URL('../downloads/video/', location.href).href }
  ];

  const items = [];

  for (const directory of directories) {
    try {
      const response = await fetchWithTimeout(directory.url, { cache: 'no-store' }, 4000);
      if (!response.ok) continue;

      const html = await response.text();
      const documentListing = new DOMParser().parseFromString(html, 'text/html');

      for (const anchor of documentListing.querySelectorAll('a[href]')) {
        const href = anchor.getAttribute('href');
        if (!href || href.startsWith('?') || href.startsWith('..') || href.endsWith('/')) continue;

        let name;
        try {
          name = decodeURIComponent(href);
        } catch {
          continue;
        }

        if (!name || name.startsWith('.') || name.includes('/') || name.includes('\\')) continue;

        const extension = name.split('.').pop().toLowerCase();
        if (!MEDIA_EXTENSIONS[directory.kind].has(extension)) continue;

        items.push({
          name,
          kind: directory.kind,
          url: new URL(href, directory.url).href,
          sizeBytes: null,
          modifiedAt: null
        });
      }
    } catch {
      // pasta ainda não existe
    }
  }

  await enrichStaticMetadata(items);
  return items;
}

async function enrichStaticMetadata(items) {
  const queue = [...items];

  const worker = async () => {
    while (queue.length > 0) {
      const item = queue.shift();

      try {
        const response = await fetchWithTimeout(item.url, { method: 'HEAD', cache: 'no-store' }, 4000);
        if (!response.ok) continue;

        const length = response.headers.get('Content-Length');
        if (length) item.sizeBytes = Number(length);

        const modified = response.headers.get('Last-Modified');
        if (modified) item.modifiedAt = new Date(modified).toISOString();
      } catch {
        // mantém sem metadados
      }
    }
  };

  const workers = Array.from({ length: Math.min(4, queue.length) }, worker);
  await Promise.all(workers);
}

function renderLibrary() {
  const list = $('#libraryList');
  const count = $('#libraryCount');
  const query = state.search.trim().toLowerCase();

  count.hidden = state.items.length === 0;
  count.textContent = String(state.items.length);

  const items = state.items
    .filter((item) => state.filter === 'all' || item.kind === state.filter)
    .filter((item) => !query || item.name.toLowerCase().includes(query))
    .sort((a, b) => {
      const dateA = a.modifiedAt ? Date.parse(a.modifiedAt) : 0;
      const dateB = b.modifiedAt ? Date.parse(b.modifiedAt) : 0;
      return dateB - dateA || a.name.localeCompare(b.name, 'pt-BR');
    });

  if (items.length === 0) {
    list.innerHTML = `
      <div class="empty-state">
        <div class="empty-icon">${ICONS.folder}</div>
        <strong>${state.items.length === 0 ? 'Nenhum arquivo por aqui ainda' : 'Nada encontrado'}</strong>
        <p>${
          state.items.length === 0
            ? 'Baixe um áudio ou vídeo e ele aparece aqui automaticamente. Os arquivos ficam em <code>downloads/</code>.'
            : 'Tente outro termo de busca ou outro filtro.'
        }</p>
        ${state.items.length === 0
          ? '<button class="ghost-btn" type="button" data-goto-download>Ir para baixar</button>'
          : ''}
      </div>`;
    return;
  }

  list.innerHTML = items.map(libraryCard).join('');
}

function libraryCard(item) {
  const isVideo = item.kind === 'video';
  const extension = item.name.split('.').pop().toUpperCase();
  const meta = [extension, formatBytes(item.sizeBytes), formatDate(item.modifiedAt)]
    .filter(Boolean)
    .join(' • ');

  return `
    <article class="library-card">
      <div class="library-top">
        <span class="file-icon ${isVideo ? 'is-video' : ''}">${isVideo ? ICONS.video : ICONS.music}</span>
        <div class="file-meta">
          <strong title="${esc(item.name)}">${esc(item.name)}</strong>
          <span>${esc(meta || item.kind)}</span>
        </div>
      </div>
      <div class="library-bottom">
        <button class="play-btn" type="button" data-play-url="${esc(item.url)}" data-kind="${esc(item.kind)}" data-name="${esc(item.name)}">
          ${ICONS.play}
          <span>Reproduzir</span>
        </button>
        <a class="icon-btn open-btn" href="${esc(item.url)}" target="_blank" rel="noopener" title="Abrir em nova aba" aria-label="Abrir em nova aba">${ICONS.open}</a>
      </div>
    </article>`;
}

function handleLibraryAction(event) {
  const play = event.target.closest('[data-play-url]');
  if (play) {
    playFile(play.dataset.kind, play.dataset.name, play.dataset.playUrl);
    return;
  }

  if (event.target.closest('[data-goto-download]')) {
    setTab('download');
  }
}

/* ---------- Players ---------- */
function playFile(kind, name, url) {
  if (kind === 'video') {
    openVideo(name, url);
    return;
  }

  const bar = $('#playerBar');
  const player = $('#audioPlayer');

  bar.hidden = false;
  $('#playerTitle').textContent = name;
  $('#playerSub').textContent = 'áudio local';
  player.src = url;
  player.play().catch(() => {
    // autoplay bloqueado: o usuário aperta play
  });
}

function closePlayer() {
  const player = $('#audioPlayer');
  player.pause();
  player.removeAttribute('src');
  player.load();
  $('#playerBar').hidden = true;
}

function openVideo(name, url) {
  const modal = $('#videoModal');
  const player = $('#videoPlayer');

  $('#videoTitle').textContent = name;
  player.src = url;

  if (!modal.open) modal.showModal();
  player.play().catch(() => {
    // autoplay bloqueado
  });
}

function closeVideo() {
  const modal = $('#videoModal');
  const player = $('#videoPlayer');

  player.pause();
  player.removeAttribute('src');
  player.load();

  if (modal.open) modal.close();
}

/* ---------- Recent history ---------- */
function addRecent(url, title) {
  state.recent = [
    { url, title: title || null, at: Date.now() },
    ...state.recent.filter((item) => item.url !== url)
  ].slice(0, 8);

  localStorage.setItem('bm.recent', JSON.stringify(state.recent));
  renderRecent();
}

function loadRecent() {
  try {
    const parsed = JSON.parse(localStorage.getItem('bm.recent') || '[]');
    return Array.isArray(parsed) ? parsed.filter((item) => item && item.url).slice(0, 8) : [];
  } catch {
    return [];
  }
}

function renderRecent() {
  const wrap = $('#historyWrap');
  const list = $('#historyList');

  wrap.hidden = state.recent.length === 0;

  list.innerHTML = state.recent
    .map((item) => {
      const id = extractVideoId(item.url) || '';
      const label = item.title || id || item.url;
      return `<button class="history-chip" type="button" data-url="${esc(item.url)}" title="${esc(label)}">
        ${ICONS.link}<span>${esc(label)}</span>
      </button>`;
    })
    .join('');
}

function useRecent(event) {
  const chip = event.target.closest('[data-url]');
  if (!chip) return;

  const input = $('#urlInput');
  input.value = chip.dataset.url;
  schedulePreview();
  input.focus();
  input.setSelectionRange(input.value.length, input.value.length);
}

/* ---------- Command helper ---------- */
function updateCommandPreview() {
  const value = $('#urlInput').value.trim() || 'https://www.youtube.com/watch?v=...';
  const flag = state.kind === 'video' ? '--video' : '--audio';
  const safeValue = value.replace(/"/g, '\\"');

  $('#commandPreview').textContent = `dotnet run --project src -- ${flag} "${safeValue}"`;
}

async function copyCommand() {
  const command = $('#commandPreview').textContent;
  const copied = await copyText(command);

  toast(
    copied ? 'Comando copiado! Cole no terminal.' : 'Não foi possível copiar o comando.',
    copied ? 'success' : 'error'
  );
}

/* ---------- Utilities ---------- */
async function pasteFromClipboard() {
  try {
    const value = await navigator.clipboard.readText();
    if (!value) throw new Error('vazio');

    const input = $('#urlInput');
    input.value = value.trim();
    schedulePreview();
    input.focus();
  } catch {
    toast('Não foi possível ler a área de transferência. Use Ctrl+V.', 'warning');
  }
}

async function copyText(text) {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    const textarea = document.createElement('textarea');
    textarea.value = text;
    textarea.setAttribute('readonly', '');
    textarea.style.position = 'fixed';
    textarea.style.opacity = '0';
    document.body.append(textarea);
    textarea.select();

    try {
      document.execCommand('copy');
      return true;
    } catch {
      return false;
    } finally {
      textarea.remove();
    }
  }
}

function extractVideoId(raw) {
  if (!raw) return null;

  const value = raw.trim();
  if (/^[\w-]{11}$/.test(value)) return value;

  let url;
  try {
    url = new URL(value.startsWith('http') ? value : `https://${value}`);
  } catch {
    return null;
  }

  const host = url.hostname.replace(/^www\./i, '').replace(/^m\./i, '');

  if (host === 'youtu.be') {
    return validVideoId(url.pathname.split('/').filter(Boolean)[0]);
  }

  if (
    host === 'youtube.com' ||
    host.endsWith('.youtube.com') ||
    host === 'youtube-nocookie.com' ||
    host.endsWith('.youtube-nocookie.com')
  ) {
    const fromQuery = validVideoId(url.searchParams.get('v'));
    if (fromQuery) return fromQuery;

    const match = url.pathname.match(/\/(?:shorts|embed|live|v)\/([\w-]{11})/);
    if (match) return match[1];
  }

  return null;
}

function validVideoId(value) {
  return typeof value === 'string' && /^[\w-]{11}$/.test(value) ? value : null;
}

function apiUrl(path) {
  if (!path) return '';
  if (/^https?:\/\//i.test(path)) return path;
  return `${API_BASE}${path.startsWith('/') ? '' : '/'}${path}`;
}

async function fetchWithTimeout(url, options = {}, timeout = 4000) {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeout);

  try {
    return await fetch(url, { ...options, signal: controller.signal });
  } finally {
    clearTimeout(timer);
  }
}

function formatBytes(bytes) {
  const value = Number(bytes);
  if (!Number.isFinite(value) || value <= 0) return '';

  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let size = value;
  let unit = 0;

  while (size >= 1024 && unit < units.length - 1) {
    size /= 1024;
    unit++;
  }

  return `${size.toFixed(unit === 0 ? 0 : 1)} ${units[unit]}`;
}

function formatDate(value) {
  if (!value) return '';

  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '';

  return date.toLocaleDateString('pt-BR', { day: '2-digit', month: 'short', year: 'numeric' });
}

function applyTheme(theme) {
  const value = theme === 'light' ? 'light' : 'dark';
  document.documentElement.dataset.theme = value;
  localStorage.setItem('bm.theme', value);
}

function esc(value) {
  return String(value ?? '').replace(/[&<>"']/g, (character) => ({
    '&': '&amp;',
    '<': '&lt;',
    '>': '&gt;',
    '"': '&quot;',
    "'": '&#39;'
  })[character]);
}

function toast(message, type = 'info') {
  const container = $('#toasts');
  const element = document.createElement('div');
  element.className = `toast is-${type}`;
  element.textContent = message;
  container.append(element);

  setTimeout(() => element.classList.add('is-out'), 3400);
  setTimeout(() => element.remove(), 3800);
}
