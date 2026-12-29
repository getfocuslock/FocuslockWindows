// FocusLock Desktop <-> Browser Live Policy Bridge
const BRIDGE = "http://127.0.0.1:47219";
const api = typeof browser !== "undefined" ? browser : chrome;

let cachedState = {
  connected: false,
  strictModeActive: false,
  isFocusOrScheduleActive: false,
  activeLabel: "",
  blockAdultSites: true,
  blockYouTubeShorts: true,
  blockInstagramReels: true,
  blockFacebookReels: true,
  blockTikTok: true,
  browserStudyModeActive: false,
  browserStudySites: [],
  websiteRules: [],
  youtubeStudyActive: false,
  ytStrictStudyOnly: true,
  ytBlockHomeFeed: false,
  ytBlockedCategories: ["GAMING", "ENTERTAINMENT", "MOVIES_ANIME", "MUSIC", "SPORTS", "NEWS_GOSSIP"],
  ytAllowedKeywords: [],
  ytBlockedKeywords: [],
  version: "1.0.0"
};

function detectBrowserName() {
  const ua = navigator.userAgent || "";
  if (ua.includes("Edg/")) return "Microsoft Edge";
  if (ua.includes("OPR/") || ua.includes("Opera")) return "Opera";
  if (ua.includes("Vivaldi")) return "Vivaldi";
  if (ua.includes("Firefox")) return "Mozilla Firefox";
  if (navigator.brave) return "Brave";
  return "Google Chrome";
}

async function pollDesktopState() {
  try {
    const resp = await fetch(BRIDGE + "/state?browser=" + encodeURIComponent(detectBrowserName()), {
      method: "GET",
      cache: "no-store"
    });
    if (resp.ok) {
      const data = await resp.json();
      cachedState = Object.assign({}, cachedState, data, { connected: true, lastSyncMs: Date.now() });
      api.storage.local.set({ focuslockState: cachedState });
    }
  } catch (e) {
    // Keep last known policy active offline/during restart!
    cachedState.connected = false;
    api.storage.local.set({ focuslockState: cachedState });
  }
}

api.storage.local.get(["focuslockState"], (res) => {
  if (res && res.focuslockState) {
    cachedState = Object.assign({}, cachedState, res.focuslockState);
  }
  pollDesktopState();
});

api.alarms.create("focuslock_poll", { periodInMinutes: 0.05 });
api.alarms.onAlarm.addListener((alarm) => {
  if (alarm && alarm.name === "focuslock_poll") {
    pollDesktopState();
  }
});
setInterval(pollDesktopState, 2000);

api.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  if (!msg || !msg.type) return;
  if (msg.type === "GET_STATE") {
    sendResponse(cachedState);
    return true;
  }
  if (msg.type === "REPORT_BLOCK") {
    fetch(BRIDGE + "/report-block", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        browser: detectBrowserName(),
        title: msg.title || "Blocked",
        detail: msg.detail || "",
        url: msg.url || ""
      })
    }).catch(() => {});
    sendResponse({ ok: true });
    return true;
  }
  if (msg.type === "WHITELIST_CHANNEL" && msg.channel && !cachedState.strictModeActive) {
    fetch(BRIDGE + "/whitelist-channel", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ channel: msg.channel })
    }).then(() => pollDesktopState()).catch(() => {});
    sendResponse({ ok: true });
    return true;
  }
});
