const api = typeof browser !== "undefined" ? browser : chrome;
api.runtime.sendMessage({ type: "GET_STATE" }, (st) => {
  const pill = document.getElementById("statusPill");
  const sub = document.getElementById("subtext");
  if (!st) return;
  if (st.connected) {
    pill.textContent = "CONNECTED TO DESKTOP";
    pill.className = "pill";
    sub.textContent = st.isFocusOrScheduleActive ? ("Active: " + (st.activeLabel || "Focus Shield")) : "Monitoring websites & YouTube live.";
  } else {
    pill.textContent = "CACHED SHIELD MODE";
    pill.className = "pill off";
    sub.textContent = "Open FocusLock Desktop to sync new rules.";
  }
  const setFlag = (id, on) => {
    const el = document.getElementById(id);
    el.textContent = on ? "ON" : "OFF";
    el.className = on ? "on" : "";
  };
  setFlag("ytState", !!st.youtubeStudyActive);
  setFlag("webState", !!(st.blockAdultSites || st.browserStudyModeActive || (st.websiteRules && st.websiteRules.length > 0)));
  setFlag("sfState", !!(st.blockYouTubeShorts || st.blockInstagramReels || st.blockFacebookReels || st.blockTikTok));
  setFlag("strictState", !!st.strictModeActive);
});
