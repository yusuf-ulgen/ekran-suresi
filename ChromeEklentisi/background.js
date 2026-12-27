// Aktif sekmenin sitesini yerel Ekran Süresi uygulamasına bildirir. Hiçbir veri internete gönderilmez.
// Gizli (incognito) pencereler: hiçbir şey kaydedilmez. Uygulamaya yalnızca "-" (kaydetme) işareti gider.
// Video/dizi sitelerinde içerik ayrıntısı da gönderilir (YouTube'da kanal adı). Diğer sitelerde tüm sayfalar tek site sayılır.
const URL_BASE = "http://127.0.0.1:47811/tab";
const HIDDEN = "-";
const DETAIL_SITES = ["youtube", "twitch", "netflix", "hbo", "max.com", "disney", "primevideo", "blutv", "exxen", "tabii", "puhutv", "gain", "mubi", "kick", "spotify", "dailymotion", "vimeo"];
let last = null;

function siteOf(url) {
  try {
    const u = new URL(url);
    if (u.protocol === "http:" || u.protocol === "https:") return u.hostname.replace(/^www\./, "");
    if (u.protocol === "chrome:") return "chrome:" + u.hostname;
    if (u.protocol === "file:") return "yerel dosya";
    return u.protocol.replace(":", "");
  } catch (e) { return ""; }
}

function titleDetail(title) {
  const t = (title || "").replace(/^\(\d+\+?\)\s*/, "").trim();
  const parts = t.split(/\s+[-|·•—–]\s+/).filter(Boolean);
  return parts.length >= 2 ? parts.slice(0, -1).join(" · ") : t;
}

// YouTube sayfasından kanal adını oku (sayfa içinde çalışır)
function ytChannel() {
  const q = (s) => document.querySelector(s);
  const p = location.pathname;
  let el = null;
  if (p.startsWith("/watch")) el = q("ytd-watch-metadata ytd-channel-name a") || q("#owner ytd-channel-name a") || q("ytd-video-owner-renderer ytd-channel-name a");
  else if (p.startsWith("/shorts")) el = q("ytd-reel-video-renderer[is-active] ytd-channel-name a") || q("ytd-reel-video-renderer[is-active] [class*=ChannelName] a") || q("ytd-reel-video-renderer[is-active] ytd-channel-name");
  else if (p.startsWith("/@") || p.startsWith("/channel") || p.startsWith("/c/")) {
    el = q("yt-dynamic-text-view-model h1") || q("ytd-c4-tabbed-header-renderer ytd-channel-name #text") || q("#channel-name #text");
    if (!el) return decodeURIComponent(p.split("/")[1] || "");
  }
  return el ? el.textContent.trim() : "";
}

async function detailFor(tab, site) {
  if (!DETAIL_SITES.some((d) => site.includes(d))) return "";
  if (site.includes("youtube.com")) {
    try {
      const [res] = await chrome.scripting.executeScript({ target: { tabId: tab.id }, func: ytChannel });
      return (res && res.result) || "";
    } catch (e) { return ""; }
  }
  return titleDetail(tab.title);
}

async function send(site, detail, force) {
  const key = site + "\u001f" + detail;
  if (!force && key === last) return;
  last = key;
  try {
    await fetch(URL_BASE + "?d=" + encodeURIComponent(site) + "&x=" + encodeURIComponent(detail || ""), { cache: "no-store" });
  } catch (e) { /* uygulama kapalı */ }
}

async function report(force) {
  try {
    const win = await chrome.windows.getLastFocused({ populate: false });
    // Odaktaki pencereyi göremiyorsak (gizli pencere) ya da pencere gizliyse: kaydetme
    if (!win || !win.focused || win.incognito) return send(HIDDEN, "", force);
    const [tab] = await chrome.tabs.query({ active: true, windowId: win.id });
    if (!tab || tab.incognito || !tab.url) return send(HIDDEN, "", force);
    const site = siteOf(tab.url) || HIDDEN;
    return send(site, await detailFor(tab, site), force);
  } catch (e) { return send(HIDDEN, "", force); }
}

chrome.tabs.onActivated.addListener(() => report(false));
chrome.tabs.onUpdated.addListener((id, info, tab) => {
  if (!tab.active) return;
  if (info.url || info.title) { report(false); setTimeout(() => report(false), 2500); }
});
chrome.windows.onFocusChanged.addListener(() => report(false));
chrome.runtime.onStartup.addListener(() => report(true));
chrome.runtime.onInstalled.addListener(() => report(true));
chrome.alarms.create("ekran-suresi", { periodInMinutes: 0.5 });
chrome.alarms.onAlarm.addListener(() => report(true));
