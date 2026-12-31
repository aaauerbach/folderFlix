const state = {
  settings: null,
  players: [],
  library: null,
  series: null,
  libraryFilter: null,
  season: null,
  focusIndex: 0,
  pendingPlay: null
};

const els = {
  folderLabel: document.getElementById("folderLabel"),
  emptyState: document.getElementById("emptyState"),
  libraryView: document.getElementById("libraryView"),
  seriesView: document.getElementById("seriesView"),
  libraryTabs: document.getElementById("libraryTabs"),
  libraryCount: document.getElementById("libraryCount"),
  libraryGrid: document.getElementById("libraryGrid"),
  banner: document.getElementById("banner"),
  btnBack: document.getElementById("btnBack"),
  btnView: document.getElementById("btnView"),
  hero: document.getElementById("hero"),
  heroEyebrow: document.getElementById("heroEyebrow"),
  heroPoster: document.getElementById("heroPoster"),
  heroTitle: document.getElementById("heroTitle"),
  heroSynopsis: document.getElementById("heroSynopsis"),
  btnContinue: document.getElementById("btnContinue"),
  seasonTabs: document.getElementById("seasonTabs"),
  episodeBoard: document.getElementById("episodeBoard")
};

function host(action, payload = {}) {
  return new Promise((resolve, reject) => {
    const id = crypto.randomUUID();
    const onMessage = (event) => {
      const data = typeof event.data === "string" ? JSON.parse(event.data) : event.data;
      if (!data || data.id !== id) return;
      window.chrome.webview.removeEventListener("message", onMessage);
      if (data.ok) resolve(data.data);
      else reject(new Error(data.error || "Falha no aplicativo."));
    };
    window.chrome.webview.addEventListener("message", onMessage);
    window.chrome.webview.postMessage({ id, action, payload });
  });
}

function showBanner(text) {
  if (!text) {
    els.banner.classList.add("hidden");
    els.banner.textContent = "";
    return;
  }
  els.banner.textContent = text;
  els.banner.classList.remove("hidden");
}

function setFolderLabel(path) {
  els.folderLabel.textContent = path || "Nenhuma pasta selecionada";
}

function render() {
  const hasLibrary = !!(state.library && state.library.series && state.library.series.length);
  const showingSeries = !!state.series;
  els.emptyState.classList.toggle("hidden", hasLibrary || showingSeries);
  els.libraryView.classList.toggle("hidden", !hasLibrary || showingSeries);
  els.seriesView.classList.toggle("hidden", !showingSeries);
  els.btnBack.classList.toggle("hidden", !showingSeries || (state.library?.series?.length || 0) <= 1);
  els.btnView.textContent = state.settings?.viewMode === "list" ? "Grade" : "Lista";
  setFolderLabel(state.library?.rootFolder);
  if (state.library?.writeWarning)
    showBanner(state.library.writeWarning);

  if (hasLibrary && !showingSeries) renderLibrary();
  if (showingSeries) renderSeries();
}

function countLabel(count, singular, plural) {
  return count === 1 ? `1 ${singular}` : `${count} ${plural}`;
}

function cardSubtitle(item) {
  if (item.isMovie) {
    if (item.watchedCount > 0 && item.watchedCount >= item.episodeCount) return "Assistido";
    if (item.inProgress) return "Em andamento";
    return "Filme";
  }
  return `${item.watchedCount}/${item.episodeCount} assistidos`;
}

function cardHtml(item) {
  return `
    <article class="poster-card" data-series="${item.key}">
      ${item.posterUrl ? `<img src="${item.posterUrl}" alt="">` : `<div class="poster-fallback">${escapeHtml(item.title)}</div>`}
      <div class="meta">
        <h3>${escapeHtml(item.title)}</h3>
        <p>${escapeHtml(cardSubtitle(item))}</p>
      </div>
    </article>
  `;
}

function renderLibrary() {
  const items = state.library.series || [];
  const movies = items.filter((item) => item.isMovie);
  const series = items.filter((item) => !item.isMovie);
  const tabs = [];
  if (movies.length) tabs.push({ id: "movies", label: "Filmes" });
  if (series.length) tabs.push({ id: "series", label: "Séries" });
  if (!tabs.some((tab) => tab.id === state.libraryFilter))
    state.libraryFilter = tabs[0]?.id || null;

  const showingMovies = state.libraryFilter === "movies";
  const visible = showingMovies ? movies : series;
  els.libraryTabs.innerHTML = tabs.map((tab) => `
    <button class="ghost ${tab.id === state.libraryFilter ? "active" : ""}" data-library-filter="${tab.id}">${tab.label}</button>
  `).join("");
  els.libraryCount.textContent = showingMovies
    ? countLabel(movies.length, "filme", "filmes")
    : countLabel(series.length, "série", "séries");
  els.libraryGrid.innerHTML = visible.map(cardHtml).join("");
}

function renderSeries() {
  const series = state.series;
  els.heroEyebrow.textContent = (series.seasons || []).length ? "Série local" : "Filme local";
  els.heroTitle.textContent = series.title;
  els.heroSynopsis.textContent = series.synopsis || "Sem sinopse ainda. Você pode corrigir a série no TVMaze ou seguir só com os arquivos locais.";
  els.hero.style.backgroundImage = series.bannerUrl ? `url("${series.bannerUrl}")` : "none";
  els.heroPoster.src = series.posterUrl || "";
  els.heroPoster.style.display = series.posterUrl ? "block" : "none";
  els.btnContinue.textContent = series.continue?.buttonText || "Assistir";

  const seasons = [...(series.seasons || [])];
  if (series.unidentified?.length) {
    seasons.push({
      season: -1,
      label: (series.seasons || []).length ? "Não identificados" : "Filme",
      episodes: series.unidentified
    });
  }
  if (state.season == null || !seasons.some((s) => s.season === state.season)) {
    state.season = seasons[0]?.season ?? null;
  }

  els.seasonTabs.innerHTML = seasons.map((s) => `
    <button class="ghost ${s.season === state.season ? "active" : ""}" data-season="${s.season}">${escapeHtml(s.label)}</button>
  `).join("");

  const current = seasons.find((s) => s.season === state.season);
  const episodes = current?.episodes || [];
  const mode = state.settings?.viewMode === "list" ? "list" : "grid";
  els.episodeBoard.className = `episode-board ${mode}`;
  els.episodeBoard.innerHTML = episodes.map((ep, index) => episodeHtml(ep, index, mode)).join("");
  highlightFocus();
}

function formatClock(seconds) {
  const total = Math.max(0, Math.floor(seconds || 0));
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  const mm = String(m).padStart(2, "0");
  const ss = String(s).padStart(2, "0");
  return h > 0 ? `${h}:${mm}:${ss}` : `${mm}:${ss}`;
}

function episodeHtml(ep, index, mode) {
  const started = (ep.positionSeconds || 0) > 1 || ep.watched;
  const progress = ep.watched ? 100 : Math.round((ep.progress || 0) * 100);
  const still = ep.stillUrl ? `<img class="episode-still" src="${ep.stillUrl}" alt="">` : `<div class="episode-still"></div>`;
  const versions = (ep.versions || []).map((v) => `
    <button class="chip" data-play-file="${v.relativePath}" data-episode="${ep.key}">${escapeHtml(v.quality || "Arquivo")}</button>
  `).join("");
  const status = ep.watched
    ? "Assistido"
    : started
      ? `Parou em ${formatClock(ep.positionSeconds)}`
      : "Não iniciado";
  return `
    <article class="episode ${mode === "list" ? "list-item" : ""}" data-index="${index}" data-episode="${ep.key}">
      <div class="still-wrap">
        ${still}
      </div>
      <div class="episode-body">
        <h3>${escapeHtml(episodeHeading(ep))}</h3>
        <p>${escapeHtml(ep.synopsis || "")}</p>
        <div class="progress"><span style="width:${progress}%"></span></div>
        <div class="${ep.watched ? "watched" : "progress-label"}">${escapeHtml(status)}</div>
        <div class="chips">${versions}</div>
        <div class="episode-actions">
          <button class="primary" data-play-episode="${ep.key}">Play</button>
          <button class="ghost" data-toggle-watched="${ep.key}">${ep.watched ? "Não assistido" : "Assistido"}</button>
          <button class="ghost" data-time="${ep.key}">Ajustar tempo</button>
          ${ep.identified === false ? `<button class="ghost" data-identify="${ep.versions?.[0]?.relativePath || ""}">Identificar</button>` : ""}
        </div>
      </div>
    </article>
  `;
}

function episodeHeading(ep) {
  const label = ep.label || "";
  const title = ep.title || "";
  if (!title || title === label) return label || title;
  if (!label) return title;
  return `${label} · ${title}`;
}

function currentEpisodes() {
  if (!state.series) return [];
  if (state.season === -1) return state.series.unidentified || [];
  return state.series.seasons.find((s) => s.season === state.season)?.episodes || [];
}

function highlightFocus() {
  document.querySelectorAll(".episode").forEach((node) => {
    node.classList.toggle("focused", Number(node.dataset.index) === state.focusIndex);
  });
}

async function openSeries(seriesKey) {
  state.series = await host("openSeries", { seriesKey });
  state.season = null;
  state.focusIndex = 0;
  render();
}

async function playEpisode(episodeKey, relativePath, restart = false) {
  const payload = {
    seriesKey: state.series.key,
    episodeKey,
    relativePath,
    restart
  };
  try {
    const result = await host("play", payload);
    if (result.needPlayer) {
      state.pendingPlay = payload;
      openPlayerModal(result.players, result.defaultPlayer);
      return;
    }
    state.series = result.series;
    showBanner(result.telemetryWarning || "");
    render();
  } catch (error) {
    showBanner(error.message);
  }
}

function openPlayerModal(players, defaultPlayer) {
  openModal(`
    <h2>Escolher player</h2>
    <p class="help">Escolha o player. Se VLC, mpv, MPC-HC ou PotPlayer não estiverem instalados, use o player padrão do Windows.</p>
    <label>Player</label>
    <select id="playerSelect">
      ${players.map((p) => `<option value="${p.id}" ${p.id === defaultPlayer ? "selected" : ""}>${escapeHtml(p.name)}</option>`).join("")}
    </select>
    <div class="modal-actions">
      <button class="ghost" data-close>Cancelar</button>
      <button class="primary" id="confirmPlayer">Reproduzir</button>
    </div>
  `);
  document.getElementById("confirmPlayer").onclick = async () => {
    try {
      const playerId = document.getElementById("playerSelect").value;
      await host("choosePlayer", { playerId });
      closeModal();
      if (state.pendingPlay) {
        const pending = state.pendingPlay;
        state.pendingPlay = null;
        const result = await host("play", { ...pending, playerId });
        state.series = result.series;
        showBanner(result.telemetryWarning || "");
        render();
      }
    } catch (error) {
      showBanner(error.message);
    }
  };
}

function openModal(html) {
  document.getElementById("modalRoot").innerHTML = `<div class="modal-backdrop"><div class="modal">${html}</div></div>`;
  document.querySelectorAll("[data-close]").forEach((button) => {
    button.addEventListener("click", closeModal);
  });
}

function closeModal() {
  document.getElementById("modalRoot").innerHTML = "";
}

async function openSettings() {
  try {
    const wizard = await host("getWizard");
    state.settings = wizard.settings;
    state.players = wizard.players || [];
  } catch (error) {
    showBanner(error.message);
  }
  const players = state.players || [];
  const askAgain = !state.settings?.defaultPlayerConfirmed;
  openModal(`
    <div class="modal-head">
      <h2>Configurações</h2>
      <button class="modal-close" data-close type="button" aria-label="Fechar">
        <svg viewBox="0 0 12 12" width="12" height="12" aria-hidden="true">
          <path d="M2.2 2.2 L9.8 9.8 M9.8 2.2 L2.2 9.8" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/>
        </svg>
      </button>
    </div>
    <div class="modal-body">
      <p class="help">O assistente pode testar VLC e MPC-HC. As configs dos players não são alteradas pelo FolderFlix.</p>
      <label>Player padrão</label>
      <select id="defaultPlayer">
        <option value="" ${askAgain ? "selected" : ""}>Perguntar sempre ao dar Play</option>
        ${players.map((p) => `<option value="${p.id}" ${!askAgain && p.id === state.settings.defaultPlayer ? "selected" : ""}>${escapeHtml(p.name)}</option>`).join("")}
      </select>
      <p class="help">Se o VLC não aparecer, use Localizar player e aponte para o vlc.exe. O instalador sozinho não conta como player instalado.</p>
      <label>Porta HTTP do VLC</label>
      <input id="vlcPort" type="number" value="${state.settings.vlcPort || 8080}" />
      <label>Senha HTTP do VLC</label>
      <input id="vlcPassword" type="password" value="${state.settings.vlcPassword || ""}" />
      <label>Porta web do MPC-HC</label>
      <input id="mpcPort" type="number" value="${state.settings.mpcPort || 13579}" />
      <label>Intervalo de captura do tempo (segundos)</label>
      <input id="telemetryInterval" type="number" min="1" max="60" value="${state.settings.telemetryIntervalSeconds || 1}" />
      <p class="help">O padrão é 1 segundo, o menor intervalo prático. Valores maiores gravam o tempo com menos frequência.</p>
      <p class="help">VLC: Ferramentas → Preferências → Mostrar tudo → Interface → Interfaces principais → Web. MPC-HC: Exibir → Opções → Player → Interface web.</p>
      <div class="modal-tools">
        <button class="ghost" id="btnTestVlc">Testar VLC</button>
        <button class="ghost" id="btnTestMpc">Testar MPC-HC</button>
        <button class="ghost" id="btnLocatePlayer">Localizar player</button>
      </div>
      <div class="modal-actions">
        <button class="ghost" data-close>Fechar</button>
        <button class="primary" id="saveSettings">Salvar</button>
      </div>
    </div>
  `);
  document.querySelector(".modal")?.classList.add("modal-scroll");
  document.getElementById("saveSettings").onclick = async () => {
    try {
      state.settings = await host("saveWizard", {
        defaultPlayer: document.getElementById("defaultPlayer").value,
        vlcPort: Number(document.getElementById("vlcPort").value),
        vlcPassword: document.getElementById("vlcPassword").value,
        mpcPort: Number(document.getElementById("mpcPort").value),
        telemetryIntervalSeconds: Number(document.getElementById("telemetryInterval").value)
      });
      closeModal();
      startSeriesRefresh();
      showBanner(state.settings.defaultPlayerConfirmed
        ? "Player padrão salvo."
        : "No próximo Play o app vai perguntar o player de novo.");
    } catch (error) {
      showBanner(error.message);
    }
  };
  document.getElementById("btnLocatePlayer").onclick = async () => {
    try {
      const result = await host("pickPlayer");
      if (result.cancelled) return;
      state.players = result.players || [];
      state.settings = result.settings;
      closeModal();
      await openSettings();
    } catch (error) {
      showBanner(error.message);
    }
  };
  document.getElementById("btnTestVlc").onclick = async () => {
    await host("saveWizard", {
      vlcPort: Number(document.getElementById("vlcPort").value),
      vlcPassword: document.getElementById("vlcPassword").value,
      mpcPort: Number(document.getElementById("mpcPort").value)
    });
    const result = await host("testVlc");
    alert(result.message);
  };
  document.getElementById("btnTestMpc").onclick = async () => {
    await host("saveWizard", {
      vlcPort: Number(document.getElementById("vlcPort").value),
      vlcPassword: document.getElementById("vlcPassword").value,
      mpcPort: Number(document.getElementById("mpcPort").value)
    });
    const result = await host("testMpc");
    alert(result.message);
  };
}

async function openTvMaze() {
  const query = prompt("Buscar série no TVMaze", state.series.title) || state.series.title;
  const hits = await host("searchTvMaze", { query });
  openModal(`
    <h2>Corrigir no TVMaze</h2>
    <div id="hitList">
      ${hits.map((hit) => `
        <div class="hit" data-show="${hit.id}">
          ${hit.posterUrl ? `<img src="${hit.posterUrl}" alt="">` : `<div class="poster-fallback"></div>`}
          <div><strong>${escapeHtml(hit.name)}</strong><div class="help">${escapeHtml(hit.premiered || "")} ${escapeHtml(hit.language || "")}</div></div>
        </div>
      `).join("") || `<p class="help">Nenhum resultado.</p>`}
    </div>
    <div class="modal-actions"><button class="ghost" data-close>Fechar</button></div>
  `);
  document.querySelectorAll(".hit").forEach((node) => {
    node.onclick = async () => {
      state.series = await host("applyTvMaze", { seriesKey: state.series.key, showId: Number(node.dataset.show) });
      closeModal();
      render();
    };
  });
}

async function swapImage(kind) {
  const picked = await host("pickImage");
  if (picked.cancelled) return;
  state.series = await host("swapImage", { seriesKey: state.series.key, kind, sourcePath: picked.path });
  render();
}

function openIdentify(relativePath) {
  openModal(`
    <h2>Ajuste manual</h2>
    <label>Nome da série</label>
    <input id="ovTitle" value="${escapeHtml(state.series.title)}" />
    <label>Temporada</label>
    <input id="ovSeason" type="number" value="1" />
    <label>Episódio</label>
    <input id="ovEpisode" type="number" value="1" />
    <div class="modal-actions">
      <button class="ghost" data-close>Cancelar</button>
      <button class="primary" id="saveOverride">Salvar</button>
    </div>
  `);
  document.getElementById("saveOverride").onclick = async () => {
    const result = await host("saveOverride", {
      relativePath,
      seriesTitle: document.getElementById("ovTitle").value,
      season: Number(document.getElementById("ovSeason").value),
      episode: Number(document.getElementById("ovEpisode").value)
    });
    state.library = result.library;
    state.series = result.series;
    closeModal();
    render();
  };
}

function openTime(episodeKey) {
  const ep = currentEpisodes().find((item) => item.key === episodeKey);
  openModal(`
    <h2>Ajustar tempo</h2>
    <label>Segundos</label>
    <input id="manualSeconds" type="number" value="${Math.floor(ep?.positionSeconds || 0)}" />
    <label>Duração em segundos (opcional)</label>
    <input id="manualDuration" type="number" value="${Math.floor(ep?.durationSeconds || 0)}" />
    <div class="modal-actions">
      <button class="ghost" data-close>Cancelar</button>
      <button class="primary" id="saveTime">Salvar</button>
    </div>
  `);
  document.getElementById("saveTime").onclick = async () => {
    const relativePath = ep?.versions?.[0]?.relativePath;
    state.series = await host("setManualTime", {
      seriesKey: state.series.key,
      episodeKey,
      relativePath,
      seconds: Number(document.getElementById("manualSeconds").value),
      duration: Number(document.getElementById("manualDuration").value)
    });
    closeModal();
    render();
  };
}

function escapeHtml(value) {
  return String(value ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;");
}

document.getElementById("btnPickEmpty").onclick = pickFolder;
document.getElementById("btnFolder").onclick = pickFolder;
document.getElementById("btnSettings").onclick = () => openSettings();
document.getElementById("btnBack").onclick = () => { state.series = null; render(); };
document.getElementById("btnView").onclick = async () => {
  const next = state.settings.viewMode === "list" ? "grid" : "list";
  state.settings = await host("setViewMode", { viewMode: next });
  render();
};
document.getElementById("btnContinue").onclick = async () => {
  const cont = state.series?.continue;
  if (!cont) return;
  await playEpisode(cont.episodeKey, null, !!cont.restartSeries);
};
document.getElementById("btnFixMeta").onclick = openTvMaze;
document.getElementById("btnPoster").onclick = () => swapImage("poster");
document.getElementById("btnBanner").onclick = () => swapImage("banner");

document.body.addEventListener("click", async (event) => {
  const filterBtn = event.target.closest("[data-library-filter]");
  if (filterBtn) {
    state.libraryFilter = filterBtn.dataset.libraryFilter;
    renderLibrary();
    return;
  }
  const seriesCard = event.target.closest("[data-series]");
  if (seriesCard) {
    await openSeries(seriesCard.dataset.series);
    return;
  }
  const seasonBtn = event.target.closest("[data-season]");
  if (seasonBtn) {
    state.season = Number(seasonBtn.dataset.season);
    state.focusIndex = 0;
    renderSeries();
    return;
  }
  const playFile = event.target.closest("[data-play-file]");
  if (playFile) {
    await playEpisode(playFile.dataset.episode, playFile.dataset.playFile);
    return;
  }
  const playEpisodeBtn = event.target.closest("[data-play-episode]");
  if (playEpisodeBtn) {
    const ep = currentEpisodes().find((item) => item.key === playEpisodeBtn.dataset.playEpisode);
    await playEpisode(playEpisodeBtn.dataset.playEpisode, ep?.versions?.[0]?.relativePath);
    return;
  }
  const watchedBtn = event.target.closest("[data-toggle-watched]");
  if (watchedBtn) {
    const ep = currentEpisodes().find((item) => item.key === watchedBtn.dataset.toggleWatched);
    const action = ep?.watched ? "markUnwatched" : "markWatched";
    state.series = await host(action, {
      seriesKey: state.series.key,
      episodeKey: ep.key,
      relativePath: ep.versions?.[0]?.relativePath
    });
    render();
    return;
  }
  const timeBtn = event.target.closest("[data-time]");
  if (timeBtn) {
    openTime(timeBtn.dataset.time);
    return;
  }
  const identifyBtn = event.target.closest("[data-identify]");
  if (identifyBtn) openIdentify(identifyBtn.dataset.identify);
});

document.addEventListener("keydown", async (event) => {
  if (document.getElementById("modalRoot").innerHTML) {
    if (event.key === "Escape") closeModal();
    return;
  }
  if (event.key === "Escape" && state.series && (state.library?.series?.length || 0) > 1) {
    state.series = null;
    render();
    return;
  }
  if (!state.series) return;
  const episodes = currentEpisodes();
  if (event.key === "ArrowRight" || event.key === "ArrowDown") {
    state.focusIndex = Math.min(episodes.length - 1, state.focusIndex + 1);
    highlightFocus();
  }
  if (event.key === "ArrowLeft" || event.key === "ArrowUp") {
    state.focusIndex = Math.max(0, state.focusIndex - 1);
    highlightFocus();
  }
  if (event.key === "Enter") {
    const ep = episodes[state.focusIndex];
    if (ep) await playEpisode(ep.key, ep.versions?.[0]?.relativePath);
  }
});

async function pickFolder() {
  const result = await host("pickFolder");
  if (result.cancelled) return;
  state.library = result.library;
  state.series = result.series;
  state.settings = result.settings;
  render();
}

async function boot() {
  try {
    const data = await host("bootstrap");
    state.settings = data.settings;
    state.players = data.players || [];
    state.library = data.library;
    state.series = data.series;
    render();
    if (data.wizardNeeded) openSettings();
  } catch (error) {
    showBanner(error.message);
    els.emptyState.classList.remove("hidden");
  }
}

let refreshTimer = null;

function startSeriesRefresh() {
  if (refreshTimer)
    clearInterval(refreshTimer);
  const seconds = Math.max(1, Number(state.settings?.telemetryIntervalSeconds) || 1);
  refreshTimer = setInterval(async () => {
    if (!state.series) return;
    try {
      state.series = await host("openSeries", { seriesKey: state.series.key });
      renderSeries();
    } catch {
      // keep current view if a refresh fails
    }
  }, seconds * 1000);
}

boot().then(startSeriesRefresh);
