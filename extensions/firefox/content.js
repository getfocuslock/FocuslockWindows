// FocusLock In-Page Enforcer: Website Blocker, Short-Form DOM Stripper & Exact YouTube Study Mode
(function () {
  const api = typeof browser !== "undefined" ? browser : chrome;
  let currentState = null;
  let allowedOnceVideoId = null;
  let lastReportedKey = "";

  function getYouTubeVideoId(url) {
    try {
      const u = new URL(url);
      if (u.pathname === "/watch") return u.searchParams.get("v") || "";
      return "";
    } catch (e) {
      return "";
    }
  }

  function removeShieldOverlay() {
    const existing = document.getElementById("focuslock-shield-overlay");
    if (existing) existing.remove();
  }

  function killAllMedia() {
    try {
      if (document.pictureInPictureElement && document.exitPictureInPicture) {
        document.exitPictureInPicture().catch(() => {});
      }
    } catch (e) {}
    const media = document.querySelectorAll("video, audio");
    for (const m of media) {
      try {
        m.pause();
        m.muted = true;
        m.currentTime = 0;
      } catch (e) {}
    }
  }

  function reportBlockOnce(key, title, detail) {
    if (key === lastReportedKey) return;
    lastReportedKey = key;
    try {
      api.runtime.sendMessage({
        type: "REPORT_BLOCK",
        title: title,
        detail: detail,
        url: location.href
      });
    } catch (e) {}
  }

  function showShieldOverlay(opts) {
    killAllMedia();
    let root = document.getElementById("focuslock-shield-overlay");
    if (root && root.dataset.shieldKey === opts.key) return;
    removeShieldOverlay();

    root = document.createElement("div");
    root.id = "focuslock-shield-overlay";
    root.dataset.shieldKey = opts.key || "block";
    root.style.cssText = [
      "position:fixed", "inset:0", "z-index:2147483647",
      "background:radial-gradient(circle at top,#1b3314 0%,#0a0b0a 45%,#060706 100%)",
      "color:#ffffff", "font-family:'Segoe UI',system-ui,sans-serif",
      "display:flex", "align-items:center", "justify-content:center",
      "padding:24px", "box-sizing:border-box"
    ].join(";");

    const card = document.createElement("div");
    card.style.cssText = [
      "max-width:460px", "width:100%", "background:#141714",
      "border:1px solid #2b3a27", "border-radius:24px", "padding:28px",
      "text-align:center", "box-shadow:0 24px 64px rgba(0,0,0,0.65)"
    ].join(";");

    const pill = document.createElement("div");
    pill.textContent = "FOCUSLOCK SHIELD";
    pill.style.cssText = [
      "display:inline-block", "padding:5px 14px", "border-radius:999px",
      "background:#1e3317", "border:1px solid #86e25b55", "color:#86e25b",
      "font-size:11px", "font-weight:800", "letter-spacing:1.2px", "margin-bottom:14px"
    ].join(";");
    card.appendChild(pill);

    const h1 = document.createElement("h1");
    h1.textContent = opts.title || "Blocked by FocusLock";
    h1.style.cssText = "margin:0 0 10px 0;font-size:24px;font-weight:800;color:#fff;";
    card.appendChild(h1);

    const p = document.createElement("p");
    p.textContent = opts.reason || "Stay locked in on your goal.";
    p.style.cssText = "margin:0 0 18px 0;font-size:14.5px;line-height:1.5;color:#b8c0b8;";
    card.appendChild(p);

    if (opts.videoTitle) {
      const meta = document.createElement("div");
      meta.textContent = opts.videoTitle + (opts.channelName ? " — " + opts.channelName : "");
      meta.style.cssText = "background:#1b1f1b;border:1px solid #2a302a;border-radius:14px;padding:10px 12px;font-size:12.5px;color:#d8dfd8;margin-bottom:18px;";
      card.appendChild(meta);
    }

    const primaryBtn = document.createElement("button");
    primaryBtn.textContent = opts.primaryLabel || "Back to Studying";
    primaryBtn.style.cssText = [
      "width:100%", "padding:14px 18px", "border-radius:999px", "border:none",
      "background:#ffffff", "color:#0a0b0a", "font-size:15px", "font-weight:800",
      "cursor:pointer", "margin-bottom:10px"
    ].join(";");
    primaryBtn.onclick = () => {
      if (opts.redirectUrl) {
        location.replace(opts.redirectUrl);
      } else if (history.length > 1) {
        history.back();
      } else {
        location.replace("about:blank");
      }
    };
    card.appendChild(primaryBtn);

    const strictOn = !!(currentState && currentState.strictModeActive);
    if (opts.allowOverride && !strictOn && opts.videoId) {
      const allowBtn = document.createElement("button");
      allowBtn.textContent = "This is a Study Video (Allow Once)";
      allowBtn.style.cssText = [
        "width:100%", "padding:11px 14px", "border-radius:999px",
        "border:1px solid #86e25b66", "background:#1b2c15", "color:#86e25b",
        "font-size:13.5px", "font-weight:700", "cursor:pointer", "margin-bottom:8px"
      ].join(";");
      allowBtn.onclick = () => {
        allowedOnceVideoId = opts.videoId;
        removeShieldOverlay();
      };
      card.appendChild(allowBtn);

      if (opts.channelName) {
        const wlBtn = document.createElement("button");
        wlBtn.textContent = "Whitelist Channel: " + opts.channelName;
        wlBtn.style.cssText = [
          "width:100%", "padding:10px 14px", "border-radius:999px",
          "border:1px solid #303630", "background:transparent", "color:#c4ccc4",
          "font-size:12.5px", "font-weight:600", "cursor:pointer"
        ].join(";");
        wlBtn.onclick = () => {
          allowedOnceVideoId = opts.videoId;
          api.runtime.sendMessage({ type: "WHITELIST_CHANNEL", channel: opts.channelName });
          removeShieldOverlay();
        };
        card.appendChild(wlBtn);
      }
    }

    root.appendChild(card);
    (document.documentElement || document.body).appendChild(root);
    reportBlockOnce(opts.key || location.href, opts.title, opts.reason);
  }

  function hideShortFormDomElements(state) {
    const host = (location.hostname || "").toLowerCase();
    if (host.includes("youtube.com") && (state.blockYouTubeShorts || state.youtubeStudyActive || state.isFocusOrScheduleActive)) {
      const selectors = [
        "ytd-reel-shelf-renderer",
        "ytd-rich-shelf-renderer[is-shorts]",
        "a[title='Shorts']",
        "ytd-mini-guide-entry-renderer a[title='Shorts']"
      ];
      for (const sel of selectors) {
        document.querySelectorAll(sel).forEach(el => { el.style.display = "none"; });
      }
    }
    if (host.includes("instagram.com") && (state.blockInstagramReels || state.isFocusOrScheduleActive)) {
      document.querySelectorAll("a[href*='/reels']").forEach(el => { el.style.display = "none"; });
    }
  }

  function inspectYouTubePage(state) {
    const host = (location.hostname || "").toLowerCase();
    if (!host.includes("youtube.com")) return false;
    if (!state.youtubeStudyActive) return false;

    const path = location.pathname || "/";
    // 1. Block Home Feed when enabled
    if (state.ytBlockHomeFeed && (path === "/" || path === "/feed/explore" || path === "/feed/trending")) {
      showShieldOverlay({
        key: "yt-home-feed",
        title: "YouTube Home Feed Hidden",
        reason: "Home recommendations are hidden during YouTube Study Mode. Search directly for your lecture instead.",
        primaryLabel: "Search Study Lectures",
        redirectUrl: "https://www.youtube.com/results?search_query=study+lecture",
        allowOverride: false
      });
      return true;
    }

    // 2. Watch Page Video Inspection
    if (path === "/watch") {
      const vid = getYouTubeVideoId(location.href);
      if (vid && vid === allowedOnceVideoId) {
        removeShieldOverlay();
        return false;
      }
      const titleEl = document.querySelector("ytd-watch-metadata h1 yt-formatted-string, h1.ytd-watch-metadata, #title h1");
      const channelEl = document.querySelector("ytd-watch-metadata ytd-channel-name a, #owner #channel-name a, #upload-info #channel-name a");
      const title = (titleEl && titleEl.textContent ? titleEl.textContent : document.title.replace(/ - YouTube$/i, "")).trim();
      const channel = (channelEl && channelEl.textContent ? channelEl.textContent : "").trim();
      const handle = (channelEl && channelEl.getAttribute("href") ? channelEl.getAttribute("href") : "").trim();

      if (!title || title.toLowerCase() === "youtube") return false;
      const decision = evaluateYouTubeVideo(title, channel, handle, state);
      if (decision && decision.shouldBlock) {
        showShieldOverlay({
          key: "yt-video-" + (vid || title),
          title: decision.title,
          reason: decision.reason,
          videoTitle: decision.videoTitle,
          channelName: decision.channelName,
          videoId: vid,
          allowOverride: true,
          primaryLabel: "Back to Study Search",
          redirectUrl: "https://www.youtube.com/results?search_query=study+lecture"
        });
        return true;
      }
    }

    return false;
  }

  function runCheck() {
    if (!currentState) return;
    hideShortFormDomElements(currentState);

    const urlBlock = evaluateUrlBlock(location.href, currentState);
    if (urlBlock) {
      showShieldOverlay({
        key: "url-" + urlBlock.type + "-" + location.href,
        title: urlBlock.title,
        reason: urlBlock.reason,
        redirectUrl: urlBlock.redirectUrl || "",
        allowOverride: false
      });
      return;
    }

    if (inspectYouTubePage(currentState)) return;
    removeShieldOverlay();
  }

  function refreshState() {
    try {
      api.storage.local.get(["focuslockState"], (res) => {
        if (res && res.focuslockState) {
          currentState = res.focuslockState;
          runCheck();
        }
      });
      api.runtime.sendMessage({ type: "GET_STATE" }, (resp) => {
        if (resp) {
          currentState = resp;
          runCheck();
        }
      });
    } catch (e) {}
  }

  refreshState();
  setInterval(refreshState, 1500);

  // Instant SPA navigation detection (YouTube / Instagram / Facebook never do full page reloads!)
  let lastHref = location.href;
  const observer = new MutationObserver(() => {
    if (location.href !== lastHref) {
      lastHref = location.href;
      runCheck();
    } else if (currentState) {
      hideShortFormDomElements(currentState);
      if (location.hostname.includes("youtube.com") && location.pathname === "/watch") {
        inspectYouTubePage(currentState);
      }
    }
  });
  observer.observe(document.documentElement || document, { childList: true, subtree: true });
})();
