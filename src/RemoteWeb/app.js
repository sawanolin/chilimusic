"use strict";
const $ = (id) => document.getElementById(id);
let gestureRevision = 0;
const android = window.ChiliAndroid;
// The actual browser credential stays in an HttpOnly cookie.
const pairedKey = "chili-web-paired";
function remembered() {
  try { return localStorage.getItem(pairedKey) === "1"; } catch { return false; }
}
function remember(paired) {
  try {
    if (paired) localStorage.setItem(pairedKey, "1");
    else localStorage.removeItem(pairedKey);
  } catch {}
}
let token = android ? (android.connected() ? "app" : "") : remembered() ? "browser" : "",
  state = null,
  page = "player",
  busy = false,
  polling = false,
  online = false;
let queueRows = [],
  queueRevision = -1,
  libraryRows = [],
  albumRows = [],
  libraryOffset = 0,
  searchSequence = 0, pickerSequence = 0, listContext = "",
  collection = null, historyStack = [], hasMore = false, cachedPage = false,
  cloudView = "picks", expanded = false, searchKind = "song", searchTerm = "";
let progressTimer = 0,
  positionSampleAt = 0;
let coverKey = "",
  coverUrl = "",
  audioKey = "",
  audioSync = false,
  audioFallback = false,
  seeking = false,
  volumeDragging = false,
  toastTimer,
  lastPositionSend = 0,
  seekRevision = -1;
const audio = $("audio");
const nativePhoneVolume =
  /iPhone|iPad|iPod/.test(navigator.userAgent) ||
  (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
function icon(name) {
  const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg"),
    use = document.createElementNS(svg.namespaceURI, "use");
  use.setAttribute("href", "#icon-" + name);
  svg.append(use);
  return svg;
}
function startProgress() {
  if (progressTimer) return;
  const frame = () => {
    progressTimer = 0;
    if (!state || document.hidden || (page !== "player" && page !== "wall")) return;
    if (!seeking) {
      const value =
        state.phoneOwner && state.output === "phone" && audio.readyState
          ? Math.max(0, audio.currentTime - (state.current?.startOffset || 0))
          : Math.min(
              state.duration || 0,
              state.position +
                (state.playing && !state.idle
                  ? Math.min((performance.now() - positionSampleAt) / 1000, 1.2)
                  : 0),
            );
      if (page === "wall") $("wall-seek").value = value;
      else {
        $("seek").value = value;
        const time = clock(value);
        if ($("position").textContent !== time) $("position").textContent = time;
      }
    }
    if (state.playing) progressTimer = setTimeout(frame, 100);
  };
  progressTimer = setTimeout(frame, 0);
}
function setIcon(button, name) {
  if (button.dataset.icon === name) return;
  button.dataset.icon = name;
  button.replaceChildren(icon(name));
}
function clock(value) {
  value = Math.max(0, Math.floor(Number(value) || 0));
  return Math.floor(value / 60) + ":" + String(value % 60).padStart(2, "0");
}
function toast(message) {
  $("toast").textContent = message;
  $("toast").hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => ($("toast").hidden = true), 4200);
}
function colors(data) {
  if (!data) return;
  Object.entries(data).forEach(([name, value]) =>
    document.documentElement.style.setProperty(
      "--" + name.replace(/[A-Z]/g, (c) => "-" + c.toLowerCase()),
      value,
    ),
  );
  document.documentElement.style.colorScheme = state?.dark ? "dark" : "light";
  document.querySelector('meta[name="theme-color"]').content = data.bg;
}
const calls = new Map();
let callId = 0;
window.chiliResult = (id, status, raw) => {
  const pending = calls.get(id);
  if (!pending) return;
  calls.delete(id);
  clearTimeout(pending.timeout);
  try {
    const data = JSON.parse(raw);
    if (status === 401 && pending.path !== "/api/pair") unpair();
    if (status === 200) pending.resolve(data);
    else pending.reject(new Error(data.error || "操作失败，请重试"));
  } catch { pending.reject(new Error("电脑返回的数据不完整")); }
};
function nativeRequest(path, body) {
  return new Promise((resolve,reject) => {
    const id = ++callId;
    const timeout = setTimeout(() => {
      calls.delete(id);
      reject(new Error("连接超时，请检查电脑和手机的网络"));
    }, 45000);
    calls.set(id,{resolve,reject,path,timeout});
    android.request(id,path,body === undefined ? "" : JSON.stringify(body));
  });
}
async function api(path, body, signal) {
  if (android) return nativeRequest(path, body);
  const sentToken = token;
  const headers = {};
  if (token) headers["X-Chili-Token"] = token;
  if (body !== undefined) headers["Content-Type"] = "application/json";
  const response = await fetch(path, {
    method: body === undefined ? "GET" : "POST",
    keepalive: path === "/api/logout",
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
    signal: signal || AbortSignal.timeout?.(path.startsWith("/api/library") || path.startsWith("/api/album") ? 45000 : 12000),
  });
  let data;
  try {
    data = await response.json();
  } catch {
    throw new Error("连接未完成，请重试");
  }
  if (sentToken !== token && path !== "/api/pair" && path !== "/api/logout") throw new Error("连接已变更");
  if (!response.ok) {
    if (response.status === 401 && sentToken && path !== "/api/pair") unpair();
    throw new Error(data.error || "操作未完成");
  }
  return data;
}
function unpair() {
  resetExtras();
  clearTimeout(progressTimer);
  progressTimer = 0;
  token = "";
  if (!android) remember(false);
  stopAudio();
  $("reconnect").hidden = true;
  $("pair").hidden = false;
  $("app").hidden = true;
  $("logout").hidden = true;
  $("connection").textContent = "未配对";
  $("connection").className = "connection";
  state = null;
}
function stopAudio() {
  audioSync = true;
  audio.pause();
  audio.removeAttribute("src");
  audio.load();
  audioKey = "";
  audioSync = false;
}
async function poll() {
  if (!token || polling) return;
  polling = true;
  try {
    const requestRevision = gestureRevision;
    const data = await api("/api/state");
    if (requestRevision !== gestureRevision && data.wall?.generation === wallVersion)
      data.wall.offset = pan * data.wall.cells;
    online = true;
    render(data);
    if (page === "queue" && queueRevision !== data.revision)
      await loadQueue(false);
  } catch (error) {
    online = false;
    if (token) {
      clearTimeout(progressTimer);
      progressTimer = 0;
      $("reconnect").hidden = false;
      $("connection").textContent = "连接中断 · 正在重连";
      if (page === "wall") $("wall-caption").textContent = "正在重连…";
      $("connection").className = "connection";
      audio.pause();
    }
  } finally {
    polling = false;
  }
}
const phoneGain = { volume:80, mute:false };
try { Object.assign(phoneGain, JSON.parse(localStorage.getItem("chili-phone-volume"))); } catch {}
function changeGain(volume, mute) {
  Object.assign(phoneGain,{volume, mute});
  try { localStorage.setItem("chili-phone-volume", JSON.stringify(phoneGain)); } catch {}
  if (android) android.gain(volume, mute);
  else { audio.volume = volume/100; audio.muted = mute; }
}
async function command(action, extra = {}) {
  if (state?.output === "phone" && (action === "volume" || action === "mute")) {
    if (!state.phoneOwner) { toast("请在播放设备上调节音量"); return; }
    changeGain(action === "volume" ? extra.value : phoneGain.volume, action === "mute" ? !phoneGain.mute : phoneGain.mute);
    render({...state});
    return state;
  }
  if (busy) {
    toast("操作处理中，请稍后再试");
    return;
  }
  busy = true;
  try {
    const data = await api("/api/command", { action, ...extra });
    render(data);
    if (page === "queue" && queueRevision !== data.revision)
      await loadQueue(false);
    return data;
  } catch (error) {
    toast(error.message);
    await poll();
  } finally {
    busy = false;
  }
}
function render(data) {
  if (data.phoneOwner && data.output === "phone") Object.assign(data,phoneGain);
  if (!state) {
    $("source").value =
      data.catalog === "navidrome" ? "server" : data.catalog || "local";
    updateLibraryView();
  }
  const first = !state;
  if(state?.current?.key!==data.current?.key || state?.lyricsRevision!==data.lyricsRevision) hideSeekTip();
  state = data;
  document.querySelectorAll("[data-position]").forEach(b=>{
    const i=+b.dataset.position;
    b.setAttribute("aria-pressed",String(i===data.seat));
    b.title=data.seatTips[i]+(data.output==="phone"?" · 仅影响电脑输出":"");
  });
  if (first) switchPage(android ? "library" : "wall");
  else renderExtras(data);
  positionSampleAt = performance.now();
  startProgress();
  colors(data.colors);
  $("pair").hidden = true;
  $("app").hidden = false;
  $("logout").hidden = false;
  $("reconnect").hidden = true;
  $("connection").textContent = "已连接";
  $("connection").className = "connection connected";
  $("theme-name").textContent = data.theme;
  $("title").textContent = data.current?.title || "尚未播放";
  $("artist").textContent = data.current
    ? [
        data.current.artist,
        data.current.album,
        data.current.preview ? "试听" : "",
      ]
        .filter(Boolean)
        .join(" · ")
    : "从曲库选择一首歌曲";
  $("favorite").classList.toggle("active", !!data.current?.favorite);
  $("favorite").disabled = !data.current;
  if (data.current) document.querySelectorAll(".row-heart").forEach(button => {
  syncMini();
    if (button.track.key === data.current.key && button.track.favorite !== data.current.favorite)
      markFavorite(button, button.track, !!data.current.favorite);
  });
  $("play-button").setAttribute("aria-label", data.playing ? "暂停" : "播放");
  setIcon($("play-button"), data.playing ? "pause" : "play");
  $("seek").max = Math.max(1, data.duration);
  $("seek").disabled = !data.current || !data.duration;
  if (!seeking) {
    $("seek").value = data.position;
    $("position").textContent = clock(data.position);
  }
  $("duration").textContent = clock(data.duration);
  if (!volumeDragging) {
    $("volume").value = data.volume;
    $("volume-value").textContent = data.volume.toFixed(1).replace(/\.0$/, "");
  }
  $("volume").hidden =
    data.output === "phone" && data.phoneOwner && nativePhoneVolume;
  if ($("volume").hidden) $("volume-value").textContent = "使用手机音量键";
  setIcon($("mute"), data.mute ? "mute" : "volume");
  $("mute").setAttribute("aria-label", data.mute ? "取消静音" : "静音");
  const mode =
    data.mode === 3 ? "shuffle" : data.mode === 0 ? "arrow" : "repeat";
  $("mode")
    .querySelector("use")
    .setAttribute("href", "#icon-" + mode);
  $("repeat-one").hidden = data.mode !== 2;
  $("mode").setAttribute("aria-label", data.modeText + "，点击切换");
  $("mode").title = data.modeText;
  $("shuffle-button").classList.toggle("active", data.mode === 3);
  $("computer-output").classList.toggle("active", data.output === "computer");
  $("phone-output").classList.toggle(
    "active",
    data.output === "phone" && data.phoneOwner,
  );
  $("computer-output").setAttribute(
    "aria-pressed",
    String(data.output === "computer"),
  );
  $("phone-output").setAttribute(
    "aria-pressed",
    String(data.output === "phone" && data.phoneOwner),
  );
  $("output-hint").textContent =
    data.output === "computer"
      ? "音乐由电脑播放"
      : data.phoneOwner
        ? "这台手机播放 · 音量独立于电脑"
        : "音乐正由另一台手机播放";
  $("decode-info").hidden = !data.phoneOwner || !data.current;
  $("decode-info").textContent = android ? android.quality() : audioFallback ? "浏览器兼容播放 · MP3" : "原始音频流 · 浏览器解码";
  $("source").querySelector('[value="server"]').disabled = !data.server;
  if (!data.server && $("source").value === "server") {
    $("source").value = data.netease ? "netease" : "local";
    updateLibraryView();
  }
  const artworkKey = data.current?.cover ? data.current.key : "";
  if (artworkKey !== coverKey) {
    coverKey = artworkKey;
    loadCover(coverKey);
  }
  renderRows($("next-list"), data.next, "preview");
  syncAudio(data);
  syncLyrics(data);
}
async function loadCover(key) {
  $("cover").hidden = true;
  $("cover-empty").hidden = false;
  if (coverUrl) {
    URL.revokeObjectURL(coverUrl);
    coverUrl = "";
  }
  if (!key) return;
  try {
    const response = await fetch("/api/cover?key=" + encodeURIComponent(key), {
      headers: { "X-Chili-Token": token },
    });
    if (!response.ok) return;
    const blob = await response.blob();
    if (key !== coverKey) return;
    coverUrl = URL.createObjectURL(blob);
    $("cover").src = coverUrl;
    $("cover").hidden = false;
    $("cover-empty").hidden = true;
  } catch {}
}
function rowButton(label, action) {
  const button = document.createElement("button");
  button.textContent = label;
  button.addEventListener("click", action);
  return button;
}
const thumbCache = new Map(),
  thumbRequests = new Map(),
  thumbObservers = new WeakMap();
function loadThumb(track, holder) {
  if (!track.cover) return;
  const show = (url) => {
    if (!url || !holder.isConnected) return;
    const image = document.createElement("img");
    image.alt = "";
    image.src = url;
    if (holder.closest("#strip"))
      holder.style.setProperty("--art", "url(" + url + ")");
    image.style.cssText =
      "width:100%;height:100%;object-fit:cover;border-radius:inherit";
    holder.replaceChildren(image);
  };
  if (thumbCache.has(track.key)) {
    show(thumbCache.get(track.key));
    return;
  }
  if (!thumbRequests.has(track.key))
    thumbRequests.set(
      track.key,
      fetch("/api/cover?key=" + encodeURIComponent(track.key), {
        headers: { "X-Chili-Token": token },
      })
        .then(async (response) =>
          response.ok ? URL.createObjectURL(await response.blob()) : null,
        )
        .then((url) => {
          thumbCache.set(track.key, url);
          if (thumbCache.size > 64) {
            const first = thumbCache.keys().next().value,
              old = thumbCache.get(first);
            if (old) URL.revokeObjectURL(old);
            thumbCache.delete(first);
          }
          return url;
        })
        .catch(() => null)
        .finally(() => thumbRequests.delete(track.key)),
    );
  thumbRequests.get(track.key).then(show);
}
function renderRows(container, rows, kind) {
  thumbObservers.get(container)?.disconnect();
  const observer = new IntersectionObserver(
    (entries) => {
      for (const entry of entries)
        if (entry.isIntersecting) {
          observer.unobserve(entry.target);
          loadThumb(entry.target.coverTrack, entry.target);
        }
    },
    { rootMargin: "100px" },
  );
  thumbObservers.set(container, observer);
  container.replaceChildren();
  if (!rows.length) {
    const empty = document.createElement("div");
    empty.className = "empty";
    empty.textContent =
      kind === "preview"
        ? "队列中没有下一首"
        : kind === "queue"
          ? "播放队列还是空的"
          : "没有找到歌曲";
    container.append(empty);
    return;
  }
  for (const track of rows) {
    const row = document.createElement("div");
    row.className =
      "song-row" + (state?.current?.key === track.key ? " current" : "");
    const main = document.createElement("button");
    main.className = "song-main";
    main.title = track.title;
    const thumb = document.createElement("span");
    thumb.className = "thumb";
    thumb.append(
      icon(
        track.index != null && track.index === state?.current?.index && kind !== "library"
          ? "play"
          : "note",
      ),
    );
    const copy = document.createElement("span");
    copy.className = "song-copy";
    const title = document.createElement("span"),
      artist = document.createElement("span");
    title.className = "song-title";
    artist.className = "song-artist";
    title.textContent = track.title;
    artist.textContent = track.artist || track.album || "未知歌手";
    copy.append(title, artist);
    main.append(thumb, copy);
    main.addEventListener("click", () =>
      kind === "album"
        ? openAlbum(track)
        : command(
            kind === "library" ? "play-track" : "queue-play",
            kind === "library"
              ? {
                  key: track.key,
                  ...(listContext ? { context: listContext } : {}),
                }
              : { index: track.index, revision: state.revision },
          ),
    );
    row.append(main);
    if (track.cover) {
      thumb.coverTrack = track;
      observer.observe(thumb);
      if (thumbCache.has(track.key)) loadThumb(track, thumb);
    }
    if (track.duration) {
      const time = document.createElement("span");
      time.className = "song-duration";
      time.textContent = clock(track.duration);
      row.append(time);
    }
    if (kind === "queue" || kind === "library") row.append(heartButton(track));
    if (kind !== "preview") {
      const more = document.createElement("button");
      more.className = "icon";
      more.setAttribute("aria-label", track.title + "的操作");
      more.append(icon("more"));
      const actions = document.createElement("div");
      actions.className = "row-actions";
      actions.hidden = true;
      more.addEventListener("click", () => (actions.hidden = !actions.hidden));
      if (kind === "queue") {
        actions.append(
          rowButton("上移", () =>
            command("queue-move", {
              index: track.index,
              to: track.index - 1,
              revision: queueRevision,
            }),
          ),
          rowButton("下移", () =>
            command("queue-move", {
              index: track.index,
              to: track.index + 1,
              revision: queueRevision,
            }),
          ),
          rowButton("移除", () =>
            command("queue-remove", {
              index: track.index,
              revision: queueRevision,
            }),
          ),
        );
        actions.children[0].disabled = track.index === 0;
        actions.children[1].disabled = track.index >= state.queueTotal - 1;
      } else if (kind === "library") {
        actions.append(
          rowButton("加入队列", () => command("add", { key: track.key })),
          rowButton("下一首播放", () =>
            command("add-next", { key: track.key }),
          ),
        );
      } else actions.append(rowButton("查看歌曲", () => openAlbum(track)));
      if (track.netease && kind !== "album")
        actions.append(rowButton("加入歌单", () => choosePlaylist(track)));
      row.append(more, actions);
    }
    container.append(row);
  }
}
let libraryScroll = 0;
function syncMini() {
  const current = state?.current;
  const visible = !!current && (page === "library" || page === "queue");
  $("mini-player").hidden = !visible;
  document.body.classList.toggle("with-mini", visible);
  if (!visible) return;
  $("mini-track").textContent = current.title;
  $("mini-artist").textContent = current.artist;
  $("mini-play").setAttribute("aria-label", state.playing ? "暂停" : "播放");
  setIcon($("mini-play"), state.playing ? "pause" : "play");
  const art = $("mini-art");
  if (art.coverTrack?.key !== current.key) {
    art.coverTrack = current;
    art.replaceChildren(icon("note"));
    if (current.cover) loadThumb(current, art);
  }
}
$("mini-title").onclick = () => switchPage("player");
$("mini-play").onclick = () => $("play-button").click();
function switchPage(tab) {
  $("toast").hidden = true;
  if (page === "library") libraryScroll = window.scrollY;
  page = tab;
  syncMini();
  startProgress();
  document.querySelectorAll(".page").forEach((p) => (p.hidden = p.id !== tab));
  document.querySelectorAll("[data-tab]").forEach((b) => {
    b.classList.toggle("active", b.dataset.tab === tab);
    if (b.dataset.tab === tab) b.setAttribute("aria-current", "page");
    else b.removeAttribute("aria-current");
  });
  document.body.classList.toggle("lyrics-mode", lyricsOpen && tab === "player");
  openExtras(tab);
  if (tab === "queue") loadQueue(false);
  if (tab === "library" && !collection && !libraryRows.length && !albumRows.length)
    search(false);
  window.scrollTo({ top: tab === "library" ? libraryScroll : 0, behavior: "instant" });
}
async function loadQueue(append) {
  try {
    const data = await api(
      "/api/queue?offset=" + (append ? queueRows.length : 0),
    );
    if (append && queueRevision !== data.revision) return loadQueue(false);
    queueRevision = data.revision;
    queueRows = append ? queueRows.concat(data.tracks) : data.tracks;
    $("queue-count").textContent = data.total + " 首";
    $("queue-more").hidden = queueRows.length >= data.total;
    renderRows($("queue-list"), queueRows, "queue");
  } catch (error) {
    toast(error.message);
  }
}
const cloudLinks = [
  ["favorites", "我喜欢", "heart", true], ["daily", "每日推荐", "daily", true],
  ["playlists", "我的歌单", "queue", true], ["recent", "最近播放", "recent", true],
  ["picks", "推荐歌单", "picks"], ["charts", "排行榜", "charts"],
  ["saved", "收藏专辑", "disc", true], ["more", "更多", "more"],
  ["quality", "精品歌单", "grid"], ["radio", "私人 FM", "shuffle", true],
  ["drive", "音乐云盘", "note", true], ["artists", "热门歌手", "library"],
  ["newest", "新碟上架", "disc"],
];
const kinds = {song:"单曲", artist:"歌手", album:"专辑", playlist:"歌单"};
function updateLinks() {
  const cloud = $("source").value === "netease";
  const links = $("cloud-links"), tabs = $("search-kinds");
  links.hidden = !cloud || !!collection || !!searchTerm;
  tabs.hidden = !cloud || !!collection || !searchTerm;
  links.replaceChildren();
  tabs.replaceChildren();
  if (!links.hidden) {
    for (const [view, label, glyph] of cloudLinks.slice(0, expanded ? undefined : 8)) {
      const btn = rowButton(view === "more" && expanded ? "收起" : label, () => {
        if (view === "more") { expanded = !expanded; updateLinks(); return; }
        cloudView = view;
        $("search").value = "";
        search(false);
      });
      btn.prepend(icon(glyph));
      if (view === "more") btn.setAttribute("aria-expanded", String(expanded));
      else btn.setAttribute("aria-pressed", String(view === cloudView));
      links.append(btn);
    }
  }
  if (!tabs.hidden) {
    for (const [kind, label] of Object.entries(kinds)) {
      const btn = rowButton(label, () => { searchKind = kind; search(false, searchTerm); });
      btn.setAttribute("aria-pressed", String(kind === searchKind));
      tabs.append(btn);
    }
  }
  $("album-back").hidden = !collection && !searchTerm;
}
function signInNeeded() {
  if (state?.neteaseLoggedIn !== false) return false;
  toast("请先在电脑端登录网易云音乐");
  return true;
}
function markFavorite(button, track, value) {
  track.favorite = value;
  button.setAttribute("aria-pressed", String(value));
  button.setAttribute("aria-label", (value ? "取消收藏" : "收藏") + "《" + track.title + "》");
}
function heartButton(track) {
  const button = document.createElement("button");
  button.className = "icon row-heart";
  button.append(icon("heart"));
  button.track = track;
  markFavorite(button, track, !!track.favorite);
  button.onclick = async () => {
    if (track.netease && signInNeeded()) return;
    const value = !track.favorite;
    button.disabled = true;
    const result = await command("favorite-track", { key:track.key, value });
    button.disabled = false;
    if (result) {
      markFavorite(button, track, value);
      toast(value ? "已收藏" : "已取消收藏");
    }
  };
  return button;
}
async function choosePlaylist(track) {
  if (signInNeeded()) return;
  const picker = $("playlist-picker"), list = $("picker-list");
  const seq = ++pickerSequence;
  list.textContent = "正在读取歌单…";
  picker.showModal();
  try {
    const data = await api("/api/library?source=netease&view=owned");
    if (seq !== pickerSequence || !picker.open) return;
    list.textContent = data.albums.length ? "" : "暂无可编辑歌单，请先在电脑上创建歌单";
    for (const item of data.albums) {
      const button = rowButton(item.title, async () => {
        picker.close();
        if (await command("playlist-add", { key:track.key, playlist:item.key }))
          toast("已加入「" + item.title + "」");
      });
      button.prepend(icon("queue"));
      list.append(button);
    }
  } catch (error) {
    if (seq === pickerSequence) list.textContent = error.message;
  }
}
$("picker-close").onclick = () => $("playlist-picker").close();
function message(text, retry) {
  const box = $("library-message");
  box.hidden = !text;
  box.textContent = text;
  if (retry) box.append(rowButton("重试", retry));
}
function drawLibrary() {
  const mixed = libraryRows.length > 0 && albumRows.length > 0;
  const cardsOnly = !libraryRows.length && !!albumRows.length;
  $("library-list").hidden = !libraryRows.length && !albumRows.length;
  renderRows($("library-list"), cardsOnly ? albumRows : libraryRows, cardsOnly ? "album" : "library");
  $("artist-albums").hidden = $("artist-albums-title").hidden = !mixed;
  renderRows($("artist-albums"), mixed ? albumRows : [], "album");
  $("play-list").hidden = !libraryRows.length;
  $("play-list").textContent = hasMore && !cachedPage && !mixed ? "播放已加载" : "播放全部";
  $("library-more").hidden = !hasMore;
  message($("library-list").hidden ? (searchTerm ? "没有找到匹配的" + kinds[searchKind] : "这里还没有内容") : "");
}
function search(append, term = $("search").value.trim()) {
  if (!append) {
    historyStack = [];
    collection = null;
    searchTerm = term;
    if ($("source").value !== "netease") searchKind = "song";
  }
  return fetchLibrary(append);
}
async function fetchLibrary(append) {
  const seq = ++searchSequence, source = $("source").value;
  const cloud = source === "netease", view = cloud ? cloudView : $("library-view").value;
  const link = cloudLinks.find(item => item[0] === view);
  if (!append) {
    libraryRows = []; albumRows = []; listContext = ""; libraryOffset = 0;
    hasMore = cachedPage = false;
    $("library-title").textContent = collection?.title || (searchTerm ? "搜索结果" :
      cloud ? link[1] : source === "server" ? $("library-view").selectedOptions[0].textContent :
      $("source").selectedOptions[0].textContent);
    updateLinks();
    drawLibrary();
  }
  $("library-more").disabled = true;
  message("加载中…");
  try {
    if (cloud && !collection && !searchTerm && link[3] && state?.neteaseLoggedIn === false) {
      message("请先在电脑端登录网易云音乐，再点这里刷新", () => fetchLibrary(false));
      return;
    }
    const cached = append && cachedPage;
    const params = new URLSearchParams({source, view:cached ? "context" : view, offset:libraryOffset});
    if (collection) params.set("key", collection.key);
    else if (searchTerm && !cached) { params.set("query", searchTerm); params.set("kind", searchKind); }
    if (listContext) params.set("context", listContext);
    const data = await api((collection && !cached ? "/api/album?" : "/api/library?") + params);
    if (seq !== searchSequence) return;
    listContext = data.context || listContext;
    libraryRows = libraryRows.concat(data.tracks);
    albumRows = albumRows.concat(data.albums);
    hasMore = data.more;
    cachedPage = !!data.cached;
    libraryOffset += 50;
    if (!append && data.total) $("library-title").textContent += " · " + data.total;
    drawLibrary();
  } catch (error) {
    if (seq === searchSequence) message(error.message || "加载失败", () => fetchLibrary(append));
  } finally {
    if (seq === searchSequence) $("library-more").disabled = false;
  }
}
function openAlbum(item) {
  historyStack.push({ collection, libraryRows, albumRows, libraryOffset, listContext, hasMore, cachedPage,
    title:$("library-title").textContent, y:window.scrollY });
  collection = item;
  window.scrollTo(0,0);
  fetchLibrary(false);
}
function goBack() {
  ++searchSequence;
  const prev = historyStack.pop();
  if (!prev) {
    $("search").value = "";
    searchKind = "song";
    search(false);
    return;
  }
  ({ collection, libraryRows, albumRows, libraryOffset, listContext, hasMore, cachedPage } = prev);
  $("library-title").textContent = prev.title;
  $("library-more").disabled = false;
  updateLinks();
  drawLibrary();
  window.scrollTo(0,prev.y);
}
function syncAudio(data) {
  if (android) return;
  if (data.output !== "phone" || !data.phoneOwner) {
    if (audioKey) stopAudio();
    return;
  }
  audio.volume = Math.max(0, Math.min(1, data.volume / 100));
  audio.muted = data.mute;
  if (!data.current) {
    stopAudio();
    return;
  }
  if (audioKey !== data.current.key) {
    audioKey = data.current.key;
    audioFallback = false;
    audio.src =
      "/api/audio?key=" +
      encodeURIComponent(audioKey) +
      "&format=original";
    audio.load();
  }
  if (audio.readyState >= 1 && !seeking && seekRevision !== data.seekRevision)
    audio.currentTime = data.position + (data.current.startOffset || 0);
  seekRevision = data.seekRevision;
  audioSync = true;
  if (data.playing && audio.paused)
    audio.play().catch(() => toast("点播放按钮开始手机播放"));
  else if (!data.playing && !audio.paused) audio.pause();
  audioSync = false;
  if ("mediaSession" in navigator && "MediaMetadata" in window) {
    navigator.mediaSession.metadata = new MediaMetadata({
      title: data.current.title,
      artist: data.current.artist,
      album: data.current.album,
    });
    navigator.mediaSession.playbackState = data.playing ? "playing" : "paused";
  }
}
if (android) {
  document.documentElement.classList.add("native");
  $("scan-code").hidden = $("desktop-host").hidden = $("host-label").hidden = false;
  $("desktop-host").value = android.address();
  $("desktop-host").required = true;
  $("scan-code").onclick = () => android.scan();
  $("pin-widget").hidden = false;
  $("pin-widget").onclick = () => android.pin();
  window.chiliScanned = host => { $("desktop-host").value = host; $("code").focus(); };
  window.chiliBack = () => {
    if ($("playlist-picker").open) $("playlist-picker").close();
    else if (page === "library" && (collection || searchTerm)) goBack();
    else if (page === "wall" && state?.wall?.pool) command("pool-close");
    else if (page === "player" && lyricsOpen) toggleLyrics();
    else if (page !== "library" && state) switchPage("library");
    else android.background();
  };
  android.gain(phoneGain.volume,phoneGain.mute);
}
$("reconnect").addEventListener("click", () => poll());
window.addEventListener("online", () => poll());
$("pair-form").addEventListener("submit", async (event) => {
  event.preventDefault();
  $("pair-button").disabled = true;
  $("pair-error").textContent = "";
  try {
    const data = await api("/api/pair", { code: $("code").value.trim(), ...(android ? {host:$("desktop-host").value.trim()} : {browser:true}) });
    token = data.token;
    $("code").value = "";
    if (!android) remember(true);
    await poll();
    if (!android && !token) $("pair-error").textContent = "请允许此网页使用 Cookie 后再配对";
  } catch (error) {
    $("pair-error").textContent = error.message;
  } finally {
    $("pair-button").disabled = false;
  }
});
$("logout").addEventListener("click", async () => {
  if (!confirm("断开与电脑的连接？下次需要重新配对。")) return;
  $("pair-button").disabled = true;
  try {
    const logout = api("/api/logout", {});
    if (!android) unpair();
    await logout;
  } catch {} finally {
    if (android) unpair();
    $("pair-button").disabled = false;
  }
});
if (!android) window.addEventListener("storage", event => {
  if (event.key !== pairedKey && event.key !== null) return;
  if (!remembered()) {
    if (token) unpair();
  } else if (!token) {
    token = "browser";
    poll();
  }
});
document
  .querySelectorAll("[data-tab]")
  .forEach((b) => b.addEventListener("click", () => switchPage(b.dataset.tab)));
document
  .querySelectorAll("[data-action]")
  .forEach((b) => b.addEventListener("click", () => command(b.dataset.action)));
$("play-button").addEventListener("click", () => {
  if (!android && state?.output === "phone" && state.phoneOwner && audio.paused) {
    audio.play().catch(() => toast("音频无法播放，请换用支持此格式的浏览器"));
    command("play");
  } else command("toggle");
});
$("phone-output").addEventListener("click", () => command("output-phone"));
$("computer-output").addEventListener("click", () =>
  command(
    "output-computer",
    !android && state?.phoneOwner
      ? {
          value: Math.max(
            0,
            audio.currentTime - (state.current?.startOffset || 0),
          ),
        }
      : {},
  ),
);
$("favorite").addEventListener("click", () => command("favorite"));
$("mode").addEventListener("click", () => command("mode"));
$("shuffle-button").addEventListener("click", async () => {
  const desired = state?.mode === 3 ? 0 : 3;
  for (let i = 0; i < 4 && state?.mode !== desired; i++) await command("mode");
});
$("mute").addEventListener("click", () => command("mute"));
$("volume").addEventListener("input", () => {
  volumeDragging = true;
  $("volume-value").textContent = $("volume").value;
  if (state?.phoneOwner) changeGain(Number($("volume").value),phoneGain.mute);
});
$("volume").addEventListener("change", () => {
  volumeDragging = false;
  command("volume", { value: Number($("volume").value) });
});
$("seek").addEventListener("input", () => {
  seeking = true;
  $("position").textContent = clock($("seek").value);
});
$("seek").addEventListener("change", () => {
  const position = Number($("seek").value);
  if (state?.phoneOwner && audio.readyState >= 1)
    audio.currentTime = position + (state?.current?.startOffset || 0);
  seeking = false;
  command("seek", { value: position });
});
$("show-queue").addEventListener("click", () => switchPage("queue"));
$("queue-more").addEventListener("click", () => loadQueue(true));
$("search-form").addEventListener("submit", event => {
  event.preventDefault();
  $("search").blur();
  searchKind = "song";
  search(false);
});
$("search").addEventListener("search", () => {
  if (!$("search").value && searchTerm) search(false);
});
$("source").addEventListener("change", () => {
  updateLibraryView();
  searchKind = "song";
  search(false);
});
$("library-view").addEventListener("change", () => search(false));
$("album-back").addEventListener("click", goBack);
$("library-more").addEventListener("click", () => search(true));
$("play-list").onclick = () => {
  if (libraryRows.length && listContext) command("play-track", {key:libraryRows[0].key, context:listContext});
};
audio.addEventListener("loadedmetadata", () => {
  if (
    state?.phoneOwner &&
    Math.abs(
      audio.currentTime - (state.position + (state.current.startOffset || 0)),
    ) > 1
  )
    audio.currentTime = state.position + (state.current.startOffset || 0);
});
let segmentEnding = false;
audio.addEventListener("timeupdate", () => {
  if (
    state?.current?.endOffset &&
    audio.currentTime >= state.current.endOffset &&
    !segmentEnding
  ) {
    segmentEnding = true;
    command("phone-ended", { key: audioKey }).finally(
      () => (segmentEnding = false),
    );
    return;
  }
  if (state?.output !== "phone" || !state.phoneOwner) return;
  if (!seeking) {
    $("seek").value = Math.max(
      0,
      audio.currentTime - (state.current?.startOffset || 0),
    );
    $("position").textContent = clock(
      Math.max(0, audio.currentTime - (state.current?.startOffset || 0)),
    );
  }
  if (Date.now() - lastPositionSend > 2500 && !audio.paused) {
    lastPositionSend = Date.now();
    api("/api/command", {
      action: "phone-position",
      key: audioKey,
      value: Math.max(0, audio.currentTime - (state.current?.startOffset || 0)),
    }).catch(() => {});
  }
});
audio.addEventListener("ended", () =>
  command("phone-ended", { key: audioKey }),
);
audio.addEventListener("error", () => {
  if (
    audioKey &&
    !audioFallback &&
    !state?.current?.local && !state?.current?.netease &&
    audio.src.includes("format=original") &&
    confirm("浏览器无法解码这首歌。是否临时改用服务器的 MP3 兼容流？")
  ) {
    audioFallback = true;
    audio.src =
      "/api/audio?key=" + encodeURIComponent(audioKey) + "&format=mp3";
    audio.load();
    if (state?.playing)
      audio.play().catch(() => toast("点播放按钮开始手机播放"));
    return;
  }
  if (audioKey) {
    toast("此音频无法在手机播放，请检查格式或服务端转码设置");
    command("pause");
  }
});
if (!android && "mediaSession" in navigator) {
  for (const [name, action] of Object.entries({
    play: "play",
    pause: "pause",
    nexttrack: "next",
    previoustrack: "previous",
  }))
    try {
      navigator.mediaSession.setActionHandler(name, () => command(action));
    } catch {}
}
document.addEventListener("visibilitychange", () => {
  if (!document.hidden) poll();
});
setInterval(() => {
  if (!document.hidden || (!android && state?.phoneOwner)) poll();
}, 1250);
api("/api/info")
  .then((data) => {
    colors(data.colors);
    document.documentElement.style.colorScheme = data.dark ? "dark" : "light";
    $("theme-name").textContent = data.theme;
  })
  .catch(() => {});
if (!android && token) {
  $("pair").hidden = true;
  $("connection").textContent = "正在恢复连接…";
  $("logout").hidden = false;
}
if (token) poll();

let lyricsOpen = false,
  lyricsStamp = "",
  lyricRows = [],
  lyricActive = -1,
  lyricManualUntil = 0,
  lyricLoading = false,
  lyricsKey = "";
function updateLibraryView() {
  const cloud = $("source").value === "netease";
  $("library-view").hidden = $("source").value !== "server";
  $("search").placeholder = cloud ? "搜歌曲、歌手、专辑、歌单" : "搜索歌曲、歌手、专辑";
  for (const option of $("library-view").options)
    option.hidden = option.disabled = ["favorites","daily"].includes(option.value);
  if ($("library-view").selectedOptions[0]?.disabled) $("library-view").value = "newest";
  updateLinks();
}
function toggleLyrics() {
  lyricsOpen = !lyricsOpen;
  document.body.classList.toggle("lyrics-mode", lyricsOpen);
  const heading = document.querySelector(".song-heading");
  if (lyricsOpen) $("phone-lyrics").before(heading);
  else $("phone-lyrics").after(heading);
  $("phone-lyrics").hidden = !lyricsOpen;
  $("artwork").hidden = lyricsOpen;
  $("lyrics-toggle").textContent = lyricsOpen ? "封面" : "歌词";
  $("lyrics-toggle").setAttribute("aria-pressed", String(lyricsOpen));
  if (lyricsOpen) {
    lyricsStamp = "";
    syncLyrics(state);
  }
}
$("lyrics-toggle").addEventListener("click", toggleLyrics);
$("artwork").addEventListener("click", toggleLyrics);
$("artwork").addEventListener("keydown", (e) => {
  if (e.key === "Enter" || e.key === " ") {
    e.preventDefault();
    toggleLyrics();
  }
});
$("lyrics-translation").addEventListener("change", () =>
  $("lyrics-lines").classList.toggle(
    "no-translation",
    !$("lyrics-translation").checked,
  ),
);
$("lyrics-lines").addEventListener(
  "wheel",
  () => {
    lyricManualUntil = Date.now() + 5000;
    $("lyrics-lines").dataset.follow = "";
    $("lyrics-follow").hidden = false;
  },
  { passive: true },
);
$("lyrics-lines").addEventListener(
  "touchstart",
  () => {
    lyricManualUntil = Date.now() + 5000;
    $("lyrics-lines").dataset.follow = "";
    $("lyrics-follow").hidden = false;
  },
  { passive: true },
);
$("lyrics-follow").addEventListener("click", () => {
  lyricManualUntil = 0;
  lyricActive = -1;
  positionLyrics();
});
async function syncLyrics(data) {
  if (!lyricsOpen || !data) return;
  if ((data.current?.key || "") !== lyricsKey) {
    lyricsKey = data.current?.key || "";
    lyricRows = [];
    lyricActive = -1;
    lyricManualUntil = 0;
    $("lyrics-lines").replaceChildren();
    $("lyrics-status").textContent = "正在加载歌词…";
  }
  const stamp = (data.current?.key || "") + ":" + data.lyricsRevision;
  if (stamp !== lyricsStamp && !lyricLoading) {
    lyricLoading = true;
    try {
      const lyrics = await api("/api/lyrics");
      if (lyrics.key !== (state?.current?.key || "")) return;
      lyricsStamp = lyrics.key + ":" + lyrics.revision;
      lyricRows = lyrics.lines;
      lyricActive = -1;
      $("lyrics-translation").parentElement.hidden = !lyricRows.some(
        (line) => line.translation,
      );
      $("lyrics-lines").dataset.follow = "";
      $("lyrics-status").textContent = lyrics.status;
      const box = $("lyrics-lines");
      box.replaceChildren();
      if (!lyricRows.length) {
        const empty = document.createElement("p");
        empty.className = "empty";
        empty.textContent = lyrics.status;
        box.append(empty);
      }
      for (const line of lyricRows) {
        const button = document.createElement("button");
        button.className = "lyric-line";
        const words = document.createElement("span");
        words.textContent = line.text;
        button.append(words);
        if (line.translation) {
          const translation = document.createElement("small");
          translation.textContent = line.translation;
          button.append(translation);
        }
        button.disabled = line.time === null;
        button.addEventListener("click", () => {
          lyricManualUntil = 0;
          command("seek", {
            value: Math.max(0, line.time - (state?.lyricOffset || 0)),
          });
        });
        box.append(button);
      }
    } catch {
    } finally {
      lyricLoading = false;
    }
  }
  positionLyrics();
}
function positionLyrics() {
  if (!lyricsOpen || !state) return;
  const position =
    state.phoneOwner && audio.readyState
      ? Math.max(0, audio.currentTime - (state.current?.startOffset || 0))
      : state.position;
  let active = -1;
  for (let i = 0; i < lyricRows.length; i++)
    if (
      lyricRows[i].time !== null &&
      lyricRows[i].time <= position + (state.lyricOffset || 0)
    )
      active = i;
  const rows = $("lyrics-lines").querySelectorAll(".lyric-line");
  if (active !== lyricActive) {
    if (rows[lyricActive]) rows[lyricActive].classList.remove("active");
    lyricActive = active;
    if (rows[active]) rows[active].classList.add("active");
  }
  if (Date.now() >= lyricManualUntil) {
    $("lyrics-follow").hidden = true;
    const row = rows[Math.max(0, active)],
      box = $("lyrics-lines");
    if (row) {
      const target =
        row.offsetTop - box.clientHeight / 2 + row.clientHeight / 2;
      if (
        box.dataset.follow !== String(active) &&
        Math.abs(box.scrollTop - target) > 3
      ) {
        box.dataset.follow = String(active);
        box.scrollTo({
          top: target,
          behavior: matchMedia("(prefers-reduced-motion: reduce)").matches
            ? "auto"
            : "smooth",
        });
      }
    }
  }
}
audio.addEventListener("timeupdate", positionLyrics);
updateLibraryView();

// The two displays share a fractional panel position, independent of DPI.
let wallData = null,
  pan = 0,
  drag = null,
  lastMove = 0,
  followFrame = 0,
  queuedPan = null,
  sending = false,
  loading = false,
  wallVersion = 0;
let tuning = null,
  reading = false,
  adjusting = false,
  bandIndex = 6,
  probe = null;
function resetExtras() {
  disposePool(); hideSeekTip(); waveData=seekDoc=null;
  for (const url of thumbCache.values()) if (url) URL.revokeObjectURL(url);
  thumbCache.clear();
  coverKey = "";
  loadCover("");
  cancelProbe();
  stopFollowing();
  tuning = wallData = drag = queuedPan = null;
  wallVersion++;
  $("strip").replaceChildren();
  $("queue-list").replaceChildren();
  $("library-list").replaceChildren();
  libraryRows = [];
  albumRows = [];
  listContext = "";
  ++searchSequence;
  ++pickerSequence;
  libraryScroll = 0;
  $("mini-art").coverTrack = null;
  $("mini-art").replaceChildren();
  $("mini-track").textContent = $("mini-artist").textContent = "";
  $("playlist-picker").close();
  $("picker-list").replaceChildren();
  $("artist-albums").replaceChildren();
  $("search").value = searchTerm = "";
  historyStack = [];
  collection = null;
  queueRows = [];
  switchPage("player");
}
function openExtras(tab) {
  hideSeekTip(); if(tab!=="wall")disposePool();
  if(tab!=="wall") { stopFollowing(); drag=null; }
  document.body.classList.toggle("stage-mode", tab === "wall");
  if (tab === "wall" && state) {
    renderExtras(state);
    if (!state.remote) command("wall-open");
  }
  if (tab === "tuning") {
    renderExtras(state);
    loadTuning();
  }
}
// Dither at CSS pixel scale. Reuse this tiny static tile between tracks.
function prepareGrain() {
  const tile = document.createElement("canvas");
  tile.width = tile.height = 96;
  const ctx = tile.getContext("2d");
  if (!ctx) return;
  const pixels = ctx.createImageData(96, 96);
  for (let i = 0; i < pixels.data.length; i += 4) {
    const tone = Math.random() * 256;
    pixels.data[i] = pixels.data[i + 1] = pixels.data[i + 2] = tone;
    pixels.data[i + 3] = 255;
  }
  ctx.putImageData(pixels, 0, 0);
  document.body.style.setProperty("--grain", "url(" + tile.toDataURL() + ")");
}
prepareGrain();

let currentTones = "";
function updateWallColors(tones) {
  const key = tones?.join() || "";
  if (key === currentTones) return;
  currentTones = key;
  ["base", "top", "light", "low"].forEach((name, i) => {
    document.body.style.setProperty("--wall-" + name, tones?.[i] || "");
  });
}
function renderExtras(data) {
  if (page === "wall") {
    $("wall-now").textContent = data.current
      ? [data.current.title, data.current.artist].filter(Boolean).join(" · ")
      : "尚未播放";
    $("wall-seek").max = Math.max(data.duration, 1);
    $("wall-seek").disabled = !data.current || !data.duration;
    if (!seeking) $("wall-seek").value = data.position;
    setIcon($("wall-toggle"), data.playing ? "pause" : "play");
    updateWallColors(data.remote ? data.wall?.tones : null);
    $("pool-open").hidden=!data.queueTotal;
    $("wall-locate").hidden=!data.wall?.active||!data.current;
    if (data.wall?.pool) renderPool(data.wall.pool);
    else { disposePool(); syncWall(data.wall); }
  }
  if (page === "tuning") {
    $("volume-label").textContent = data.output === "phone" ? "手机音量" : data.exclusive ? "电脑独占音量" : "电脑音量";
    if (!adjusting) {
      $("fine-volume").value = data.volume;
      $("volume-readout").textContent = data.volume + "%";
    }
    $("return-pc").hidden = data.output === "computer";
    $("exclusive").checked = data.exclusive;
    $("silent").textContent = data.mute ? "取消静音" : "静音";
    if (tuning?.revision !== data.tuningRevision) loadTuning();
  }
}
$("wall-library").onclick = $("pick-song").onclick = () =>
  switchPage("library");
$("wall-queue").onclick = () => switchPage("queue");
$("wall-more").onclick = $("wall-now").onclick = () => switchPage("player");
$("wall-pause").onclick = () =>
  command(state?.remote ? "wall-pause" : "wall-open");
$("wall-tune").onclick = () => switchPage("tuning");
$("wall-toggle").onclick = () => $("play-button").click();
$("wall-seek").oninput = () => {
  seeking = true;
};
$("wall-seek").onchange = (e) => {
  $("seek").value = e.target.value;
  $("seek").dispatchEvent(new Event("change"));
};
const surface = $("mosaic"),
  strip = $("strip");
function syncWall(w) {
  if (!w?.active) {
    stopFollowing();
    wallVersion = 0;
    wallData = drag = queuedPan = null;
    strip.replaceChildren();
    $("wall-empty").hidden = false;
    $("wall-caption").textContent = state.remote ? "远程播放" : "专辑墙";
    $("wall-pause").hidden = state.remote;
    $("wall-pause").textContent = "同步电脑";
    return;
  }
  $("wall-pause").hidden = false;
  $("wall-pause").textContent = w.paused ? "继续流动" : "暂停流动";
  $("wall-caption").textContent = "远程播放   ·   " + w.count + " 首";
  const position = w.offset / w.cells;
  if (w.generation !== wallVersion) {
    stopFollowing();
    wallVersion = w.generation;
    wallData = drag = queuedPan = null;
    strip.replaceChildren();
    lastMove = 0;
    pan = position;
    drawWall();
    return;
  }
  if (drag || sending || queuedPan || Date.now() - lastMove < 550) return;
  stopFollowing();
  const start = pan, distance = position - start;
  if (Math.abs(distance) < .001 || document.hidden || !wallData ||
      matchMedia("(prefers-reduced-motion: reduce)").matches) {
    pan = position;
    drawWall();
    return;
  }
  // Keep pan equal to the rendered position, including during automatic drift.
  // A new touch can then take over without finishing a pending CSS transition.
  const from = performance.now();
  const duration = w.paused || Math.abs(distance) > .25 ? 160 : 1210;
  function follow(now) {
    const progress = Math.min(1, Math.max(0, (now - from) / duration));
    pan = start + distance * progress;
    drawWall();
    followFrame = progress < 1 ? requestAnimationFrame(follow) : 0;
  }
  followFrame = requestAnimationFrame(follow);
}
function stopFollowing() {
  cancelAnimationFrame(followFrame);
  followFrame = 0;
}
async function loadPanels() {
  if (loading || page !== "wall") return;
  loading = true;
  const requested = Math.floor(pan), generation = wallVersion;
  let received = false;
  try {
    const data = await api("/api/wall?panel=" + requested);
    received = true;
    if (data.position.generation !== wallVersion || page !== "wall") return;
    wallData = data;
    $("wall-empty").hidden = true;
    let old = new Map(
      Array.from(strip.children).map((c) => [c.dataset.key, c]),
    );
    let keep = new Set();
    const { cells, units, first } = data;
    data.tracks.forEach((t, i) => {
      let p = first + Math.floor(i / cells.length),
        j = i % cells.length,
        key = [p, j, t.key].join(":");
      let tile = old.get(key);
      let [x, y, d] = cells[j];
      if (p & 1) x = 2 - x - d;
      if (!tile) {
        tile = document.createElement("button");
        tile.dataset.key = key;
        tile.setAttribute("aria-label", "播放 " + t.title);
        tile.append(icon("note"));
        const image = document.createElement("span");
        tile.append(image);
        const caption = document.createElement("b");
        caption.textContent = t.title;
        tile.append(caption);
        tile.onclick = (e) => {
          if (!suppressTap || e.detail === 0)
            command("wall-play", { key: t.key, revision: state.revision });
        };
        strip.append(tile);
        loadThumb(t, image);
      }
      tile.style.cssText =
        "left:" +
        x * 50 +
        "%;top:" +
        (p - first + y / units) * 100 +
        "%;width:" +
        d * 50 +
        "%;height:" +
        (d / units) * 100 +
        "%";
      tile.classList.toggle("large", d === 2);
      keep.add(key);
    });
    old.forEach((node, key) => {
      if (!keep.has(key)) node.remove();
    });
    drawWall();
  } catch (e) {
    if (page === "wall") toast(e.message);
  } finally {
    loading = false;
    if (page === "wall" && wallVersion && (generation !== wallVersion ||
        (received && requested !== Math.floor(pan)))) loadPanels();
  }
}
function drawWall() {
  if (!wallData || wallData.first + 2 !== Math.floor(pan)) loadPanels();
  if (wallData) {
    strip.style.transform =
      "translate3d(0," + (wallData.first - pan) * 100 + "%,0)";
  }
}
async function flushPan() {
  if (sending || !queuedPan) return;
  sending = true;
  try {
    while (queuedPan && token) {
      const payload = queuedPan;
      queuedPan = null;
      await api("/api/command", payload);
      if (queuedPan) await new Promise((resolve) => setTimeout(resolve, 16));
    }
  } catch {
    queuedPan = null;
    toast("专辑墙已变化，正在同步");
    poll();
  } finally {
    sending = false;
  }
}
let suppressTap = false;
surface.onpointerdown = (e) => {
  if (!e.isPrimary || e.button !== 0 || !wallData || e.target.closest(".wall-head")) return;
  stopFollowing();
  suppressTap = false;
  drag = { id:e.pointerId, y:e.clientY, start:pan, moved:false,
    height:strip.getBoundingClientRect().height };
};
function moveWall(e) {
  if (drag?.id !== e.pointerId || !drag.height) return;
  const delta = drag.y - e.clientY;
  if (!drag.moved) {
    if (Math.abs(delta) < 5 || e.type !== "pointermove") return;
    drag.moved = suppressTap = true;
    surface.setPointerCapture(e.pointerId);
  }
  pan = drag.start + delta / drag.height;
  gestureRevision++;
  lastMove = Date.now();
  drawWall();
  queuedPan = { action:"wall-pan", generation:wallVersion, value:pan };
  flushPan();
}
surface.onpointermove = moveWall;
function endWallGesture(e) {
  if (drag?.id !== e.pointerId) return;
  if (drag.moved) {
    if (e.type === "pointerup") moveWall(e);
    lastMove = Date.now();
  }
  drag = null;
}
surface.onpointerup = surface.onpointercancel = endWallGesture;
surface.onlostpointercapture = (e) => {
  // Touch implicitly captures the tile first. Its loss bubbles up when we
  // capture the pointer on the persistent container during the first move.
  if (e.target === surface) endWallGesture(e);
};
surface.ondragstart = (e) => e.preventDefault();

async function tune(operation, args = {}) {
  if (!tuning) return;
  const data = await command("tune", {
    operation,
    revision: tuning.revision,
    ...args,
  });
  if (data) await loadTuning();
  return data;
}
const active = (el, on) => {
  el.classList.toggle("active", on);
  el.setAttribute("aria-pressed", String(on));
};
const db = (n) => (n == null ? "未测量" : "−" + n + " dB");
async function loadTuning() {
  if (reading || page !== "tuning") return;
  reading = true;
  try {
    const t = await api("/api/tuning");
    if (!token) return;
    let changed = t.room.seat !== tuning?.room.seat;
    tuning = t;
    const r = t.room,
      phones = r.seat === 2;
    document
      .querySelectorAll("[data-seat]")
      .forEach((b) => active(b, +b.dataset.seat === r.seat));
    $("speaker").hidden = phones;
    $("phones").hidden = !phones;
    if (changed) {
      cancelProbe();
      $("probe-status").textContent = "";
      $("cut-l").value = $("cut-r").value = "";
    }
    if (!phones) {
      const s = r.speakers[r.seat];
      $("left").textContent = db(s.left);
      $("right").textContent = db(s.right);
      $("speaker-bypass").textContent = s.bypass ? "启用校正" : "旁路校正";
      $("measure").textContent =
        t.measuring || probe
          ? "停止测量"
          : navigator.mediaDevices?.getUserMedia
            ? "开始测量"
            : "播放测量音";
      if (!navigator.mediaDevices?.getUserMedia) $("recording").open = true;
      return;
    }
    const p = r.profiles[r.profile],
      bands = p.useB ? p.b : p.a;
    $("profiles").replaceChildren(
      ...r.profiles.map((x, i) => new Option(x.name, i)),
    );
    $("profiles").value = r.profile;
    active($("curve-a"), !p.bypass && !p.useB);
    active($("curve-b"), !p.bypass && p.useB);
    active($("ab"), p.bypass);
    $("attenuation").textContent =
      (p.bypass ? "已旁路" : p.useB ? "曲线 B" : "曲线 A") +
      "  ·  共用预衰减 " +
      db(p.headroom);
    $("bands").replaceChildren(
      ...bands.map(
        (b, i) =>
          new Option(
            i +
              1 +
              " · " +
              t.labels[i] +
              "   " +
              b.hz +
              " Hz   " +
              b.gain +
              " dB",
            i,
          ),
      ),
    );
    $("bands").value = bandIndex;
    $("undo").disabled = !t.undo;
    showBand();
  } catch (e) {
    toast(e.message);
  } finally {
    reading = false;
  }
}
function showBand() {
  const r = tuning.room,
    p = r.profiles[r.profile],
    b = (p.useB ? p.b : p.a)[bandIndex];
  $("gain").value = b.gain;
  $("q").value = b.q;
  $("hz").value = b.hz;
  $("band-tip").textContent = tuning.tips[bandIndex];
  labels();
}
function labels() {
  $("gain-label").value = $("gain").value + " dB";
  $("q-label").value = Number($("q").value).toFixed(1);
}
$("bands").onchange = (e) => {
  bandIndex = +e.target.value;
  showBand();
};
$("q").oninput = $("gain").oninput = labels;
$("apply-band").onclick = () => {
  const value = $("hz").valueAsNumber;
  if (!(value >= 20 && value <= 20000))
    return toast("中心频率范围为 20–20000 Hz");
  tune("band", {
    value,
    index: bandIndex,
    gain: +$("gain").value,
    q: +$("q").value,
  }).then((d) => {
    if (d) toast("已应用这一段");
  });
};
$("profiles").onchange = (e) => tune("profile", { index: +e.target.value });
$("create-profile").onclick = async () => {
  let name = $("new-name").value.trim();
  if (!name) return toast("请输入档案名称");
  if (await tune("create", { name })) $("new-name").value = "";
};
document
  .querySelectorAll("[data-seat]")
  .forEach((b) => (b.onclick = () => tune("seat", { index: +b.dataset.seat })));
$("curve-a").onclick = () => tune("curve", { index: 0 });
$("curve-b").onclick = () => tune("curve", { index: 1 });
$("copy").onclick = async () => {
  if (await tune("copy")) toast("已复制到另一组");
};
$("zero").onclick = () => tune("reset");
$("undo").onclick = () => tune("undo");
$("speaker-bypass").onclick = $("ab").onclick = () => tune("bypass");
$("exclusive").onchange = async (e) => {
  if (!(await tune("exclusive", { value: +e.target.checked })))
    e.target.checked = state.exclusive;
};
$("return-pc").onclick = () => $("computer-output").click();
$("silent").onclick = () => command("mute");
$("fine-volume").oninput = (e) => {
  adjusting = true;
  $("volume-readout").textContent = e.target.value + "%";
};
$("fine-volume").onchange = (e) => {
  adjusting = false;
  command("volume", { value: +e.target.value });
};
$("quieter").onclick = () =>
  command("volume", { value: Math.max(0, state.volume - 0.5) });
$("louder").onclick = () =>
  command("volume", { value: Math.min(100, state.volume + 0.5) });
$("save-cuts").onclick = async () => {
  let value = $("cut-l").valueAsNumber,
    gain = $("cut-r").valueAsNumber;
  if (![value, gain].every((x) => x >= 0 && x <= 12))
    return toast("请填写 0 到 12 dB 的左右削减量");
  if (await tune("correct", { index: tuning.room.seat, value, gain }))
    toast("校正已保存到电脑");
};

// Compare narrow-band energy, aligning the four known tones to the recording.
function cuts(samples, rate) {
  const step = Math.round(rate * 0.05),
    n = Math.floor(samples.length / step);
  if (n < 77 || n > 1200) throw Error("请导入含完整测量音的 4 到 60 秒录音");
  function spectrum(hz) {
    const c = 2 * Math.cos((2 * Math.PI * hz) / rate);
    return Array.from({ length: n }, (_, i) => {
      let a = 0,
        b = 0;
      for (let j = i * step; j < (i + 1) * step; j++) {
        const v = samples[j] + c * a - b;
        b = a;
        a = v;
      }
      return Math.sqrt(Math.max(0, a * a + b * b - c * a * b)) / step;
    });
  }
  const bins = [spectrum(500), spectrum(80)];
  const mean = (arr, start) =>
    arr.slice(start, start + 10).reduce((a, b) => a + b, 0) / 10;
  let best = -Infinity,
    levels;
  for (let i = 0; i <= n - 70; i++) {
    let row = [],
      score = 0;
    for (let k = 0; k < 4; k++) {
      const signal = mean(bins[k % 2], i + 20 * k),
        noise = mean(bins[1 - (k % 2)], i + 20 * k);
      row.push(signal);
      score += Math.log((signal + 1e-8) / (noise + 1e-6));
    }
    if (score > best && Math.min(...row) > 0.000025) {
      levels = row;
      best = score;
    }
  }
  if (!levels || best < 5) throw Error("测量音不完整或噪声过大，请重新录制");
  return [0, 2].map((i) =>
    Math.min(
      12,
      Math.max(0, Math.round(200 * Math.log10(levels[i + 1] / levels[i])) / 10),
    ),
  );
}
async function analyse(blob, seat) {
  if (!blob || blob.size > 20000000) throw Error("请使用 20 MB 以内的短录音");
  let ctx = new AudioContext();
  try {
    const audio = await ctx.decodeAudioData(await blob.arrayBuffer());
    if (tuning.room.seat !== seat || !token) return;
    if (audio.duration > 60) throw Error("录音请控制在 60 秒以内");
    const samples = audio.getChannelData(0);
    if (audio.numberOfChannels > 1) {
      const right = audio.getChannelData(1);
      for (let i = 0; i < samples.length; i++)
        samples[i] = (samples[i] + right[i]) * 0.5;
    }
    const result = cuts(samples, audio.sampleRate);
    $("cut-l").value = result[0];
    $("cut-r").value = result[1];
    $("probe-status").textContent =
      "测量完成，请核对削减量后保存。手机麦克风和自动增益会影响结果。";
  } finally {
    ctx.close();
  }
}
$("capture").onchange = async (e) => {
  try {
    if (e.target.files[0]) await analyse(e.target.files[0], tuning.room.seat);
  } catch (err) {
    $("probe-status").textContent = err.message;
  } finally {
    e.target.value = "";
  }
};
function cancelProbe() {
  if (!probe) return;
  let p = probe;
  probe = null;
  clearTimeout(p.timer);
  p.stream?.getTracks().forEach((t) => t.stop());
  if (p.rec?.state === "recording") p.rec.stop();
}
$("measure").onclick = async () => {
  if (tuning.measuring || probe) {
    cancelProbe();
    await tune("stop");
    $("probe-status").textContent = "测量已停止";
    return;
  }
  if (state.mute || !state.volume || state.output !== "computer")
    return toast("请切回电脑播放并解除静音");
  const p = { seat: tuning.room.seat };
  probe = p;
  const status = $("probe-status");
  try {
    if (navigator.mediaDevices?.getUserMedia && window.MediaRecorder) {
      const stream = await navigator.mediaDevices.getUserMedia({
        audio: {
          autoGainControl: false,
          noiseSuppression: false,
          echoCancellation: false,
        },
      });
      if (probe !== p) {
        stream.getTracks().forEach((t) => t.stop());
        return;
      }
      p.stream = stream;
      p.rec = new MediaRecorder(stream);
      const chunks = [];
      p.rec.ondataavailable = (e) => chunks.push(e.data);
      p.rec.onstop = async () => {
        if (probe !== p) return;
        cancelProbe();
        try {
          await analyse(new Blob(chunks), p.seat);
        } catch (err) {
          status.textContent = err.message;
        }
        loadTuning();
      };
      p.rec.start();
    }
    if (!(await tune("measure"))) throw Error("无法开始，请检查电脑输出设备");
    if (probe !== p) return;
    status.textContent = p.rec
      ? "测量中，请保持安静…"
      : "电脑正在播放测量音。录音完成后请选择导入。";
    p.timer = setTimeout(() => {
      if (p.rec?.state === "recording") {
        p.rec.stop();
        p.stream.getTracks().forEach((t) => t.stop());
      } else {
        cancelProbe();
        loadTuning();
      }
    }, 6000);
  } catch (err) {
    cancelProbe();
    status.textContent =
      err.name === "NotAllowedError"
        ? "没有麦克风权限，请使用录音导入。"
        : err.message;
    $("recording").open = true;
  }
};
window.addEventListener("pagehide", cancelProbe);

// Coalesce touch moves. The final camera position always follows an in-flight frame.
let phonePool, pendingFrame, postingFrame=false;
async function sendFrame(m){
  pendingFrame=m;
  if(postingFrame)return;
  postingFrame=true;
  try {
    while(pendingFrame && phonePool){
      const msg=pendingFrame; pendingFrame=null;
      try{await api("/api/command",msg)}catch{poll()}
    }
  }finally{postingFrame=false}
}
function disposePool(){
  if(!phonePool)return;
  phonePool.dispose(); phonePool=null;pendingFrame=null;
  $("pool-phone").hidden=true;$("mosaic").hidden=false;
  $("wall").classList.remove("in-pool");
}
function renderPool(snapshot){
  if(!phonePool){
    stopFollowing();drag=queuedPan=wallData=null;wallVersion=0;
    $("mosaic").hidden=true;$("pool-phone").hidden=false;
    $("wall").classList.add("in-pool");
    phonePool=createTidalRoom($("pool-phone"),{
      art:(index,generation)=>api("/api/pool-art?index="+index+"&generation="+generation),
      send:m=>{
        if(m.action==="pool-frame")sendFrame(m);
        else if(m.action==="wall")command("pool-close");
        else if(m.action==="library")switchPage("library");
        else command(m.action,m)
      }
    });
  }
  phonePool.update(snapshot);
}
$("pool-open").onclick=()=>command("pool-open");
$("wall-locate").onclick=async()=>{
  drag=queuedPan=null;stopFollowing();lastMove=0;
  await command("wall-locate");
};
for(const button of document.querySelectorAll("[data-position]")){
  button.onclick=()=>command("quick-seat",{index:+button.dataset.position,revision:state.tuningRevision});
}
const seekTip=$("seek-preview");
let seekDoc, seekRequest, waveData, waveRequest;
function hideSeekTip(){seekTip.hidden=true}
function showSeekTip(bar,value){
  if(!state?.current || bar.disabled)return;
  const rect=bar.getBoundingClientRect(),key=state.current.key,rev=state.lyricsRevision;
  const time=Math.max(0,Math.min(+bar.max,value));
  seekTip.hidden=false;
  seekTip.style.left=Math.max(0,Math.min(innerWidth-seekTip.offsetWidth,rect.left+rect.width*time/bar.max-seekTip.offsetWidth/2))+"px";
  seekTip.style.bottom=Math.max(0,innerHeight-rect.top+6)+"px";
  const draw=()=>{
    const lines=seekDoc?.key===key&&seekDoc.revision===rev?seekDoc.lines:[];
    let i=lines.length-1;
    while(i>=0&&(lines[i].time==null||lines[i].time>time+state.lyricOffset))i--;
    seekTip.firstElementChild.textContent=clock(time);
    for(let j=-1;j<=1;j++){
      const line=lines[i+j];
      seekTip.children[j+2].textContent=line?.time!=null?line.text:"";
    }
  };
  draw();seekTip.dataset.time=time;
  const canvas=seekTip.lastElementChild;
  const peaks=waveData?.key===key?waveData.peaks:[];
  canvas.hidden=!peaks.length;
  if(peaks.length){
    const g=canvas.getContext("2d");
    g.clearRect(0,0,256,32);
    peaks.forEach((p,i)=>{
      g.fillStyle=i<peaks.length*time/bar.max?"#afedec":"#6e8295";
      const h=Math.max(1,p*.32);
      g.fillRect(i*2,(32-h)/2,1.4,h)
    })
  }else if(!waveRequest && waveData?.key!==key){
    waveRequest=api("/api/wave").then(d=>{
      if(state?.current?.key!==d.key)return;
      waveData=d;
      if(!seekTip.hidden)showSeekTip(bar,+seekTip.dataset.time)
    }).catch(()=>{}).finally(()=>waveRequest=null)
  }
  if(!seekRequest&&(seekDoc?.key!==key||seekDoc.revision!==rev)){
    seekRequest=api("/api/lyrics").then(d=>{
      if(state?.current?.key!==d.key||d.revision!==state.lyricsRevision)return;
      seekDoc=d;
      if(!seekTip.hidden)showSeekTip(bar,+seekTip.dataset.time);
    }).catch(()=>{}).finally(()=>seekRequest=null)
  }
}
for(const bar of [$("seek"),$("wall-seek")]){
  bar.addEventListener("input",()=>showSeekTip(bar,+bar.value));
  bar.addEventListener("pointermove",e=>{
    if(e.pointerType==="mouse"&&!seeking){
      const r=bar.getBoundingClientRect();
      showSeekTip(bar,(e.clientX-r.left)*bar.max/r.width)
    }
  });
  for(const type of ["change","blur","pointerup","pointerleave","pointercancel"])
    bar.addEventListener(type,()=>{if(type==="pointercancel")seeking=false;hideSeekTip()});
}
