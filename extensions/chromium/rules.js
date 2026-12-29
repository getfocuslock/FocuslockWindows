// FocusLock Exact Rules Engine (mirrors Android YouTubeVideoInspector & BrowserUrlInspector 100%)
const FOCUSLOCK_BRIDGE_URL = "http://127.0.0.1:47219";

const ADULT_DOMAINS = [
  "pornhub.com", "xvideos.com", "xnxx.com", "xhamster.com",
  "redtube.com", "youporn.com", "spankbang.com", "tube8.com",
  "eporner.com", "brazzers.com", "onlyfans.com", "chaturbate.com",
  "stripchat.com", "livejasmin.com", "camsoda.com", "bongacams.com",
  "rule34.xxx", "nhentai.net", "hanime.tv", "hentaihaven.xxx",
  "erome.com", "motherless.com", "beeg.com", "tnaflix.com",
  "drtuber.com", "xvids.com", "porntrex.com", "hqporner.com",
  "ixxx.com", "sxyprn.com"
];

const ADULT_KEYWORDS = [
  "pornhub", "xvideos", "xnxx", "xhamster", "redtube", "youporn",
  "spankbang", "chaturbate", "stripchat", "nhentai", "rule34",
  "hentai", "nsfw", "/porn", "porn.", "xxx."
];

const YT_CATEGORIES = {
  GAMING: [
    "gameplay", "walkthrough", "playthrough", "speedrun", "esports",
    "free fire", "freefire", "bgmi", "pubg", "gta 5", "gta v", "gta 6", "gta vi",
    "minecraft", "valorant", "fortnite", "roblox", "codm", "call of duty",
    "clash of clans", "clash royale", "brawl stars", "fifa", "fc 25", "fc 26",
    "headshot", "1v4", "clutch", "rank push", "booyah", "kill montage",
    "montage", "fragmovie", "gaming", "gamer", "ps5", "xbox", "resident evil",
    "elden ring", "cyberpunk", "genshin", "honkai", "twitch highlights", "stream highlights"
  ],
  ENTERTAINMENT: [
    "roast", "prank", "vlog", "daily vlog", "mini vlog", "reaction",
    "reacts to", "reacting to", "stand up comedy", "standup", "comedy",
    "funny moments", "try not to laugh", "memes", "meme review", "challenge",
    "24 hours", "last to leave", "unboxing", "skit", "parody", "exposed",
    "controversy", "drama", "carryminati", "mrbeast", "triggered insaan",
    "fukra insaan", "elvish", "sourav joshi", "ashish chanchlani", "bhuvan bam",
    "bb ki vines", "harsh beniwal", "samay raina", "tanmay bhat", "round2hell",
    "podcast clips"
  ],
  MOVIES_ANIME: [
    "official trailer", "teaser", "trailer breakdown", "ending explained",
    "movie explained", "movie review", "film review", "best scenes",
    "full movie", "bollywood", "hollywood", "web series", "netflix", "prime video",
    "anime", "amv", "anime edit", "manga recap", "subbed", "dubbed",
    "marvel", "mcu", "avengers", "spider-man", "batman", "deadpool",
    "jujutsu kaisen", "one piece", "naruto", "bleach", "demon slayer", "attack on titan",
    "solo leveling", "my hero academia", "chainsaw man", "dragon ball",
    "muse asia", "muse india", "crunchyroll", "box office", "k-drama", "kdrama"
  ],
  MUSIC: [
    "official music video", "official video", "music video", "full song",
    "lyrical video", "lyrics video", "audio song", "mashup", "remix",
    "jukebox", "live concert", "rap song", "diss track", "hip hop",
    "arijit singh", "honey singh", "badshah", "diljit", "ap dhillon",
    "karan aujla", "sidhu moose", "t-series", "zee music"
  ],
  SPORTS: [
    "ipl", "cricket highlights", "match highlights", "football highlights",
    "goals", "wicket", "world cup", "champions league", "premier league",
    "wwe", "ufc", "nba highlights", "f1 highlights", "virat kohli", "rohit sharma"
  ],
  NEWS_GOSSIP: [
    "breaking news", "live news", "prime time", "debate", "election",
    "celebrity", "gossip", "paparazzi", "bigg boss", "shark tank",
    "roadies", "splitsvilla", "kapil sharma", "trending now", "viral video"
  ]
};

const STUDY_SIGNALS = [
  "lecture", "tutorial", "course", "chapter", "ncert", "jee", "neet", "upsc",
  "gate", "cbse", "icse", "class 9", "class 10", "class 11", "class 12",
  "physics", "chemistry", "mathematics", "maths", "calculus", "algebra",
  "trigonometry", "biology", "organic", "inorganic", "thermodynamics",
  "electrostatics", "optics", "mechanics", "programming", "python", "java",
  "kotlin", "c++", "javascript", "dsa", "algorithm", "data structure",
  "machine learning", "sql", "computer science", "revision", "one shot",
  "oneshot", "pyq", "mock test", "exam", "solution", "derivation", "formula",
  "study with me", "pomodoro", "lofi study", "focus music", "khan academy",
  "physics wallah", "mohit tyagi", "mathongo", "eduniti", "3blue1brown",
  "unacademy", "vedantu", "magnet brains", "apna college", "codewithharry", "veritasium"
];

function compactNorm(s) {
  return (s || "").toLowerCase().replace(/[^a-z0-9]/g, "");
}

function normalizeHost(rawUrl) {
  try {
    const u = new URL(rawUrl);
    return (u.hostname || "").toLowerCase().replace(/^www\./, "").replace(/^m\./, "");
  } catch (e) {
    return "";
  }
}

function evaluateUrlBlock(rawUrl, state) {
  if (!state || !rawUrl) return null;
  if (/^(chrome|edge|brave|opera|vivaldi|about|moz-extension|chrome-extension|file):/i.test(rawUrl)) {
    return null;
  }
  const host = normalizeHost(rawUrl);
  if (!host || host === "127.0.0.1" || host === "localhost") return null;
  const lowerUrl = rawUrl.toLowerCase();

  // 1. Adult Site Filter (Always enforced when enabled)
  if (state.blockAdultSites) {
    for (const d of ADULT_DOMAINS) {
      if (host === d || host.endsWith("." + d)) {
        return {
          title: "Adult Content Blocked",
          reason: "FocusLock Adult Site Filter blocked " + host + ".",
          allowOverride: false,
          type: "ADULT"
        };
      }
    }
    for (const kw of ADULT_KEYWORDS) {
      if (lowerUrl.includes(kw)) {
        return {
          title: "Adult Content Blocked",
          reason: "FocusLock Adult Site Filter blocked this page.",
          allowOverride: false,
          type: "ADULT"
        };
      }
    }
  }

  // 2. Short-Form Web Blocker (YouTube Shorts, Instagram Reels, FB Reels, TikTok, Spotlight)
  const ytStudyNow = !!state.youtubeStudyActive;
  const shortsBlocked = !!state.blockYouTubeShorts || ytStudyNow || !!state.isFocusOrScheduleActive;
  if (shortsBlocked && (host.includes("youtube.com") || host === "youtu.be") && lowerUrl.includes("/shorts")) {
    return {
      title: "YouTube Shorts Blocked",
      reason: ytStudyNow
        ? "Shorts are always blocked during YouTube Study Mode."
        : "FocusLock Short-Form Shield blocked YouTube Shorts.",
      allowOverride: false,
      type: "SHORTS",
      redirectUrl: "https://www.youtube.com/results?search_query=study+lecture"
    };
  }
  if ((state.blockInstagramReels || state.isFocusOrScheduleActive) &&
      host.includes("instagram.com") && (lowerUrl.includes("/reels") || lowerUrl.includes("/reel/"))) {
    return {
      title: "Instagram Reels Blocked",
      reason: "FocusLock Short-Form Shield blocked Instagram Reels.",
      allowOverride: false,
      type: "REELS"
    };
  }
  if ((state.blockFacebookReels || state.isFocusOrScheduleActive) &&
      host.includes("facebook.com") && (lowerUrl.includes("/reel") || lowerUrl.includes("/watch"))) {
    return {
      title: "Facebook Reels Blocked",
      reason: "FocusLock Short-Form Shield blocked Facebook Reels.",
      allowOverride: false,
      type: "REELS"
    };
  }
  if ((state.blockTikTok || state.isFocusOrScheduleActive) && host.includes("tiktok.com")) {
    return {
      title: "TikTok Blocked",
      reason: "FocusLock Short-Form Shield blocked TikTok.",
      allowOverride: false,
      type: "SHORTS"
    };
  }

  // 3. Explicit Website & Keyword Block Rules
  const rules = Array.isArray(state.websiteRules) ? state.websiteRules : [];
  for (const r of rules) {
    if (!r || !r.enabled || !r.pattern) continue;
    const pat = r.pattern.toLowerCase().replace(/^https?:\/\//, "").replace(/^www\./, "").replace(/\/+$/, "");
    if (!pat) continue;
    // Never full-block YouTube while YouTube Study Mode is active so video-level study filtering runs!
    if (ytStudyNow && (host.includes("youtube.com") || host === "youtu.be") && pat.includes("youtube")) {
      continue;
    }
    if (r.isKeyword) {
      if (lowerUrl.includes(pat)) {
        return {
          title: "Website Blocked",
          reason: "Matched blocked keyword \"" + pat + "\".",
          allowOverride: false,
          type: "WEBSITE"
        };
      }
    } else {
      if (host === pat || host.endsWith("." + pat)) {
        return {
          title: "Website Blocked",
          reason: host + " is on your FocusLock blocklist.",
          allowOverride: false,
          type: "WEBSITE"
        };
      }
    }
  }

  // 4. Browser Study Mode (Whitelist-only browsing during Focus / Schedule / Strict Lock!)
  if (state.browserStudyModeActive) {
    // Allow YouTube if YouTube Study Mode is also active
    if (ytStudyNow && (host.includes("youtube.com") || host === "youtu.be")) {
      return null;
    }
    const allowed = Array.isArray(state.browserStudySites) ? state.browserStudySites : [];
    const isAllowed = allowed.some(d => {
      const clean = (d || "").toLowerCase().replace(/^https?:\/\//, "").replace(/^www\./, "").replace(/\/+$/, "");
      return clean && (host === clean || host.endsWith("." + clean));
    });
    if (!isAllowed) {
      return {
        title: "Browser Study Mode Active",
        reason: host + " is not on your allowed study websites list.",
        allowOverride: false,
        type: "STUDY_WHITELIST"
      };
    }
  }

  return null;
}

function evaluateYouTubeVideo(title, channel, handle, state) {
  if (!state || !state.youtubeStudyActive) return null;
  const fullLower = ((title || "") + " " + (channel || "") + " " + (handle || "")).toLowerCase();
  const fullCompact = compactNorm(fullLower);
  if (fullCompact.length < 2) return null;

  // 1. User's explicit blocked keywords always win
  const blockedKws = Array.isArray(state.ytBlockedKeywords) ? state.ytBlockedKeywords : [];
  for (const kw of blockedKws) {
    const clean = (kw || "").trim().toLowerCase();
    const cNorm = compactNorm(clean);
    if (clean && (fullLower.includes(clean) || (cNorm.length >= 4 && fullCompact.includes(cNorm)))) {
      return {
        shouldBlock: true,
        title: "Distracting Video Blocked",
        reason: "Matched blocked keyword \"" + kw + "\".",
        videoTitle: title,
        channelName: channel
      };
    }
  }

  // 2. User's explicit allowed study channels / keywords always pass
  const allowedKws = Array.isArray(state.ytAllowedKeywords) ? state.ytAllowedKeywords : [];
  for (const kw of allowedKws) {
    const clean = (kw || "").trim().toLowerCase();
    const cNorm = compactNorm(clean);
    if (clean && (fullLower.includes(clean) || (cNorm.length >= 4 && fullCompact.includes(cNorm)))) {
      return { shouldBlock: false };
    }
  }

  // 3. Enabled distraction categories
  const enabledCats = Array.isArray(state.ytBlockedCategories) ? state.ytBlockedCategories : Object.keys(YT_CATEGORIES);
  for (const catKey of enabledCats) {
    const words = YT_CATEGORIES[catKey];
    if (!words) continue;
    for (const w of words) {
      if (fullLower.includes(w)) {
        return {
          shouldBlock: true,
          title: "YouTube Study Mode",
          reason: "Blocked distraction (" + catKey.replace("_", " ") + "): matched \"" + w + "\".",
          videoTitle: title,
          channelName: channel
        };
      }
    }
  }

  // 4. Strict Study-Only Mode: require a study signal if enabled
  if (state.ytStrictStudyOnly) {
    const hasStudySignal = STUDY_SIGNALS.some(sig => fullLower.includes(sig));
    if (!hasStudySignal) {
      return {
        shouldBlock: true,
        title: "Strict YouTube Study Mode",
        reason: "This video does not match your study channels or academic topics.",
        videoTitle: title,
        channelName: channel
      };
    }
  }

  return { shouldBlock: false };
}
