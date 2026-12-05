import { makeAutoObservable, runInAction } from "mobx";
import { INITIAL_CUMULATIVE_CATALOG } from "../api/catalogData";
import {
  AggregatedMediaItem,
  calculateCumulativeRating,
  CustomListEntry,
  encryptedBackendClient,
  ExternalRatingSource,
  fetchLiveMediaSnapshot,
  MediaCategoryType,
  RATING_SOURCE_DEFINITIONS,
  searchLiveMultiApisDetailed,
  UserReviewItem,
  WatchlistEntry,
} from "../api/ratingApis";
import { EncryptionInspectionLog } from "../security/payloadCrypto";
import { sanitizeUserText } from "../security/inputSanitizer";

const DEFAULT_REVIEWS: UserReviewItem[] = [];

const DEFAULT_WATCHLIST: WatchlistEntry[] = [
  {
    id: "wl-1",
    userId: "11111111-1111-1111-1111-111111111111",
    externalMediaId: "comic-watchmen-1986",
    title: "Watchmen #1–12 (Absolute Edition)",
    mediaType: "ComicBook",
    posterUrl:
      "https://images.unsplash.com/photo-1612036782180-6f0b6cd846fe?auto=format&fit=crop&w=900&q=80",
    cumulativeAverage: 95.6,
    userPersonalScore: 98,
    status: "Completed",
    notes: "Re-read the Absolute Edition with Dave Gibbons' annotations.",
    updatedAt: "2026-11-12T10:00:00Z",
  },
  {
    id: "wl-2",
    userId: "11111111-1111-1111-1111-111111111111",
    externalMediaId: "movie-spiderverse-2023",
    title: "Spider-Man: Across the Spider-Verse",
    mediaType: "Movie",
    posterUrl:
      "https://image.tmdb.org/t/p/original/8Vt6mWEReuy4Of61Lnj5Xj704m8.jpg",
    cumulativeAverage: 89.2,
    userPersonalScore: 95,
    status: "Completed",
    notes: "Watched in IMAX Dolby Vision.",
    updatedAt: "2026-11-13T16:00:00Z",
  },
  {
    id: "wl-3",
    userId: "11111111-1111-1111-1111-111111111111",
    externalMediaId: "comic-saga-2012",
    title: "Saga (Image Comics Series)",
    mediaType: "ComicBook",
    posterUrl:
      "https://images.unsplash.com/photo-1588497859490-85d1c17db96d?auto=format&fit=crop&w=900&q=80",
    cumulativeAverage: 93.2,
    userPersonalScore: 94,
    status: "Reading",
    notes: "Currently on Compendium One, Issue #42.",
    updatedAt: "2026-11-14T20:00:00Z",
  },
  {
    id: "wl-4",
    userId: "11111111-1111-1111-1111-111111111111",
    externalMediaId: "tv-invincible-2021",
    title: "Invincible",
    mediaType: "TvSeries",
    posterUrl:
      "https://image.tmdb.org/t/p/original/dMOpdkrDC5dQxqNydgKxXjBKyAc.jpg",
    cumulativeAverage: 90.1,
    userPersonalScore: 93,
    status: "Watching",
    notes: "Caught up through Season 3.",
    updatedAt: "2026-11-15T11:30:00Z",
  },
];

const DEFAULT_LISTS: CustomListEntry[] = [
  {
    id: "list-1",
    userId: "11111111-1111-1111-1111-111111111111",
    ownerUsername: "comicwarden",
    name: "Essential 90+ Cumulative Score Masterpieces",
    description:
      "Comics, movies, and series that achieved Universal Acclaim across Critic, Audience, and ComicVine indices.",
    isPublic: true,
    externalMediaIds: [
      "comic-watchmen-1986",
      "comic-sandman-1989",
      "movie-dark-knight-2008",
      "movie-spiderverse-2023",
      "tv-xmen-97-2024",
    ],
    createdAt: "2026-11-01T12:00:00Z",
  },
  {
    id: "list-2",
    userId: "11111111-1111-1111-1111-111111111111",
    ownerUsername: "comicwarden",
    name: "Gotham Noir: Page to Screen",
    description:
      "Comparing Frank Miller's Batman: Year One with Christopher Nolan and Matt Reeves' adaptations.",
    isPublic: true,
    externalMediaIds: [
      "comic-batman-year-one-1987",
      "movie-dark-knight-2008",
      "movie-the-batman-2022",
    ],
    createdAt: "2026-11-05T15:00:00Z",
  },
];

export type AnimeDexSkinId =
  | "navy_blue"
  | "sky_blue"
  | "daylight"
  | "diablo"
  | "oled"
  | "tokyo_night"
  | "dracula"
  | "nord"
  | "catppuccin"
  | "sakura";

export type ExplorerViewMode = "grid" | "list" | "thumbnail";

export interface AnimeDexSkinOption {
  id: AnimeDexSkinId;
  name: string;
  tagline: string;
  accent: string;
  bgPreview: string;
}

export const ANIMEDEX_SKINS: AnimeDexSkinOption[] = [
  {
    id: "navy_blue",
    name: "Navy Blue",
    tagline: "Primary Theme • Deep Navy, Black & Slate Grey",
    accent: "#2563eb",
    bgPreview: "#060913",
  },
  {
    id: "sky_blue",
    name: "Sky Blue",
    tagline: "Luminous Sky Cyan, Midnight & Cool Grey",
    accent: "#38bdf8",
    bgPreview: "#07101c",
  },
  {
    id: "daylight",
    name: "Daylight Ivory",
    tagline: "Crisp Light Mode • Alabaster, Slate & Royal Navy",
    accent: "#1d4ed8",
    bgPreview: "#f8fafc",
  },
  {
    id: "diablo",
    name: "Diablo Crimson",
    tagline: "Blood-Red Glassmorphism & Obsidian",
    accent: "#e11d48",
    bgPreview: "#08060a",
  },
  {
    id: "oled",
    name: "Abyss OLED",
    tagline: "Pitch-Black Contrast • Neon Edge",
    accent: "#3b82f6",
    bgPreview: "#000000",
  },
  {
    id: "tokyo_night",
    name: "Tokyo Night",
    tagline: "Cyber Indigo & Electric Magenta",
    accent: "#7aa2f7",
    bgPreview: "#1a1b26",
  },
  {
    id: "dracula",
    name: "Dracula",
    tagline: "Gothic Purple & Vampire Pink",
    accent: "#ff79c6",
    bgPreview: "#282a36",
  },
  {
    id: "nord",
    name: "Nord Frost",
    tagline: "Arctic Slate & Glacial Cyan",
    accent: "#88c0d0",
    bgPreview: "#2e3440",
  },
  {
    id: "catppuccin",
    name: "Catppuccin Mocha",
    tagline: "Warm Espresso & Mauve Pastel",
    accent: "#cba6f7",
    bgPreview: "#1e1e2e",
  },
  {
    id: "sakura",
    name: "Sakura Blossom",
    tagline: "Cherry-Blossom Glassmorphism",
    accent: "#fb7185",
    bgPreview: "#160c14",
  },
];

const SEARCH_STOP_WORDS = new Set([
  "the",
  "a",
  "an",
  "of",
  "and",
  "in",
  "to",
  "for",
]);

export function normalizeSearchString(val: string): string {
  if (!val) return "";
  return val
    .toLowerCase()
    .replace(/[-_:.!?',"()#–—’“”/&+=]/g, " ")
    .replace(/\s+/g, " ")
    .trim();
}

export function scoreSearchMatch(
  item: AggregatedMediaItem,
  rawQuery: string
): number {
  if (!rawQuery) return 1;
  const clean = rawQuery.trim();
  if (!clean) return 1;

  const normalizedQuery = normalizeSearchString(clean);
  if (!normalizedQuery) return 1;

  const queryTokens = normalizedQuery.split(" ").filter(Boolean);
  if (queryTokens.length === 0) return 1;

  // Filter out non-discriminative stop words when multiple tokens are entered
  const nonStopTokens = queryTokens.filter((t) => !SEARCH_STOP_WORDS.has(t));
  const tokensToCheck = nonStopTokens.length > 0 ? nonStopTokens : queryTokens;

  const normalizedTitle = normalizeSearchString(item.title || "");
  const normalizedMeta = normalizeSearchString(
    [
      item.publisherOrStudio,
      item.creatorOrDirector,
      item.mediaType,
      item.mediaType === "ComicBook" ? "comic comic book graphic novel" : "",
      item.mediaType === "TvSeries" ? "tv television series streaming show" : "",
      item.mediaType === "Movie" ? "movie cinema film blockbuster" : "",
      item.mediaType === "Game" ? "game video game mobile game pc console board game tabletop" : "",
      String(item.releaseYear),
      item.cumulativeRating?.consensusTier || "",
      ...(item.genres || []),
    ].join(" ")
  );
  const normalizedOverview = normalizeSearchString(item.overview || "");

  const rawPool = [
    item.title,
    item.publisherOrStudio,
    item.creatorOrDirector,
    item.overview,
    item.mediaType,
    String(item.releaseYear),
    ...(item.genres || []),
  ]
    .join(" ")
    .toLowerCase();
  const normalizedPool = `${normalizedTitle} ${normalizedMeta} ${normalizedOverview}`;
  const compactPool = rawPool.replace(/[\s\-_:.!?',"()#–—’“”/&+=]/g, "");

  let matchedCount = 0;
  let score = 0;

  for (const token of tokensToCheck) {
    const compactToken = token.replace(/[\s\-_:.!?',"()#–—’“”/&+=]/g, "");
    const inTitle = normalizedTitle.includes(token);
    const inMeta = normalizedMeta.includes(token);
    const inOverview = normalizedOverview.includes(token);
    const inFallback =
      rawPool.includes(token) ||
      (compactToken.length >= 3 && compactPool.includes(compactToken));

    if (inTitle || inMeta || inOverview || inFallback) {
      matchedCount++;
      if (inTitle) score += 90;
      if (inMeta) score += 45;
      if (inOverview) score += 15;
      if (!inTitle && !inMeta && !inOverview && inFallback) score += 20;
    }
  }

  // Short queries (1-2 tokens) require all tokens; longer phrases allow >= 65% overlap
  const minRequired =
    tokensToCheck.length <= 2
      ? tokensToCheck.length
      : Math.max(2, Math.ceil(tokensToCheck.length * 0.65));

  if (matchedCount < minRequired) {
    return 0;
  }

  // Strong relevance boosts for exact, prefix, and multi-token title matches
  if (normalizedTitle === normalizedQuery) score += 1000;
  else if (normalizedTitle.startsWith(normalizedQuery)) score += 650;
  else if (normalizedTitle.includes(normalizedQuery)) score += 420;
  else if (normalizedPool.includes(normalizedQuery)) score += 180;

  if (matchedCount === tokensToCheck.length) {
    score += 240;
  }

  return score;
}

export function matchesSearchItem(
  item: AggregatedMediaItem,
  rawQuery: string
): boolean {
  return scoreSearchMatch(item, rawQuery) > 0;
}

const LIVE_EXTERNAL_ID_PREFIXES = [
  "tmdb-",
  "omdb-",
  "tvmaze-",
  "movie-itunes-",
  "anilist-",
  "comic-jikan-",
  "comicvine-",
  "hardcover-",
  "googlebooks-",
  "applebooks-",
  "book-ol-",
  "rawg-",
  "cheapshark-",
  "appstore-game-",
  "bgg-",
];

export function isLiveExternalId(externalId: string): boolean {
  const lower = String(externalId || "").toLowerCase();
  return LIVE_EXTERNAL_ID_PREFIXES.some((prefix) => lower.startsWith(prefix));
}

export function cleanTitleForLiveLookup(title: string): string {
  return String(title || "")
    .replace(/\([^)]*\)/g, " ")
    .replace(/#\d+(?:\s*[–-]\s*\d+)?/g, " ")
    .replace(/\s+/g, " ")
    .trim();
}

export function canonicalTitleKey(title: string): string {
  const cleaned = cleanTitleForLiveLookup(title)
    .normalize("NFKD")
    .replace(/[\u0300-\u036f]/g, "")
    .toLowerCase()
    .replace(/&/g, " and ")
    .replace(/[^a-z0-9]+/g, " ")
    .trim();
  if (cleaned.startsWith("the ")) return cleaned.slice(4);
  if (cleaned.startsWith("an ")) return cleaned.slice(3);
  if (cleaned.startsWith("a ")) return cleaned.slice(2);
  return cleaned;
}

function itemsMatchCanonical(
  a: AggregatedMediaItem,
  b: AggregatedMediaItem
): boolean {
  if (a.mediaType !== b.mediaType) return false;
  const ka = canonicalTitleKey(a.title);
  const kb = canonicalTitleKey(b.title);
  if (!ka || ka !== kb) return false;
  if (a.mediaType === "ComicBook" || a.mediaType === "Game") return true;
  if (!a.releaseYear || !b.releaseYear) return true;
  return Math.abs(a.releaseYear - b.releaseYear) <= 1;
}

function normalizeMediaCategoryValue(raw: any): MediaCategoryType {
  if (raw === 0 || raw === "Movie") return "Movie";
  if (raw === 1 || raw === "TvSeries") return "TvSeries";
  if (raw === 2 || raw === "ComicBook") return "ComicBook";
  if (raw === 3 || raw === "Game") return "Game";
  const lower = String(raw || "").toLowerCase();
  if (lower === "tvseries") return "TvSeries";
  if (lower === "comicbook") return "ComicBook";
  if (lower === "game") return "Game";
  return "Movie";
}

function normalizeServerReview(raw: any): UserReviewItem {
  return {
    id: String(raw?.id || `rev-${Date.now()}`),
    userId: String(raw?.userId || "11111111-1111-1111-1111-111111111111"),
    username: String(raw?.username || "member"),
    externalMediaId: String(raw?.externalMediaId || ""),
    mediaTitle: String(raw?.mediaTitle || ""),
    mediaType: normalizeMediaCategoryValue(raw?.mediaType),
    score: Math.max(0, Math.min(100, Number(raw?.score ?? 0))),
    headline: String(raw?.headline || ""),
    reviewText: String(raw?.reviewText || ""),
    containsSpoilers: Boolean(raw?.containsSpoilers),
    helpfulVotes: Number(raw?.helpfulVotes ?? 1),
    createdAt: raw?.createdAt ? String(raw.createdAt) : new Date().toISOString(),
  };
}

function normalizeServerWatchlistEntry(raw: any): WatchlistEntry {
  const rawScore = raw?.userPersonalScore;
  const parsedScore =
    rawScore !== null &&
    rawScore !== undefined &&
    rawScore !== "" &&
    Number.isFinite(Number(rawScore))
      ? Math.max(0, Math.min(100, Number(rawScore)))
      : null;
  return {
    id: String(raw?.id || `wl-${Date.now()}`),
    userId: String(raw?.userId || "11111111-1111-1111-1111-111111111111"),
    externalMediaId: String(raw?.externalMediaId || ""),
    title: String(raw?.title || ""),
    mediaType: normalizeMediaCategoryValue(raw?.mediaType),
    posterUrl: String(raw?.posterUrl || ""),
    cumulativeAverage: Number(raw?.cumulativeAverage ?? 0),
    userPersonalScore: parsedScore,
    status: (raw?.status || "PlanToWatch") as WatchlistEntry["status"],
    notes: String(raw?.notes || ""),
    updatedAt: raw?.updatedAt ? String(raw.updatedAt) : new Date().toISOString(),
  };
}

function readStoredAuthContext(): { userId: string | null; token: string | null } {
  try {
    if (typeof window === "undefined") return { userId: null, token: null };
    const saved = window.localStorage.getItem("ct_user_profile");
    if (!saved) return { userId: null, token: null };
    const parsed = JSON.parse(saved);
    return {
      userId: typeof parsed?.id === "string" && parsed.id ? parsed.id : null,
      token:
        typeof parsed?.accessToken === "string" && parsed.accessToken
          ? parsed.accessToken
          : null,
    };
  } catch {
    return { userId: null, token: null };
  }
}

function reviewMatchesMediaItem(
  rev: UserReviewItem,
  item: { externalId: string; title: string; mediaType: MediaCategoryType }
): boolean {
  if (rev.externalMediaId === item.externalId) return true;
  if (rev.mediaType !== item.mediaType) return false;
  const rk = canonicalTitleKey(rev.mediaTitle);
  const ik = canonicalTitleKey(item.title);
  return Boolean(rk && ik && rk === ik);
}

function isVitestRuntime(): boolean {
  return (
    typeof import.meta !== "undefined" &&
    (import.meta as any).env?.MODE === "test"
  );
}

export default class RatingStore {
  catalog: AggregatedMediaItem[] = [...INITIAL_CUMULATIVE_CATALOG];
  isLoadingCatalog: boolean = false;
  selectedCategory: "All" | MediaCategoryType = "All";
  selectedGenre: string = "All";
  searchQuery: string = "";
  minCumulativeScore: number = 0;
  sortBy:
    | "cumulative_desc"
    | "critic_desc"
    | "audience_desc"
    | "comic_desc"
    | "polarizing_desc"
    | "votes_desc"
    | "year_desc" = "cumulative_desc";

  // UI Theme & Layout state (Defaults to Navy Blue, Black & Grey primary theme)
  activeSkin: AnimeDexSkinId = "navy_blue";
  liteMode: boolean = false;
  explorerViewMode: ExplorerViewMode = "grid";
  shortcutsModalOpen: boolean = false;
  communityDrawerOpen: boolean = false;

  selectedItem: AggregatedMediaItem | null = null;

  // Maximum of 3 compare slots (Slot 1, Slot 2, Slot 3)
  comparisonSlots: (string | null)[] = [
    "comic-watchmen-1986",
    "movie-dark-knight-2008",
    "tv-invincible-2021",
  ];
  compareModalOpen: boolean = false;
  weightsModalOpen: boolean = false;

  customWeights: Record<string, number> = {};
  useCustomWeights: boolean = false;

  reviews: UserReviewItem[] = [...DEFAULT_REVIEWS];
  reportedReviewIds: string[] = [];
  watchlist: WatchlistEntry[] = [...DEFAULT_WATCHLIST];
  customLists: CustomListEntry[] = [...DEFAULT_LISTS];
  encryptionLogs: EncryptionInspectionLog[] = [];
  isSearchingLiveApis: boolean = false;
  isSearchPending: boolean = false;
  liveSearchResultsByQuery: Record<string, AggregatedMediaItem[]> = {};
  liveItemsByExternalId: Record<string, AggregatedMediaItem> = {};
  lastSearchUsedFallback: boolean = false;
  hydratingExternalId: string | null = null;
  private liveHydratedExternalIds = new Set<string>();
  private hydratingInFlight = new Set<string>();

  constructor() {
    makeAutoObservable(this);
    this.initDefaultWeights();
    this.hydrateFromStorage();
    this.applyDomThemeAttributes();
    if (!isVitestRuntime()) {
      this.fetchBackendCatalog();
      void this.fetchAllReviews();
      const auth = readStoredAuthContext();
      if (auth.token) {
        void this.syncUserDashboardFromBackend(auth.token);
      }
    }
  }

  fetchBackendCatalog = async () => {
    this.isLoadingCatalog = true;
    try {
      const res = await encryptedBackendClient.sendEncryptedGet<AggregatedMediaItem[]>("/media");
      if (res.fromBackend && Array.isArray(res.data) && res.data.length > 0) {
        runInAction(() => {
          const weightsToApply = this.useCustomWeights
            ? this.customWeights
            : undefined;
          const normalizeItem = (item: AggregatedMediaItem): AggregatedMediaItem => ({
            ...item,
            cumulativeRating: calculateCumulativeRating(
              item.cumulativeRating.sources,
              weightsToApply
            ),
          });
          // Merge incoming backend items with client catalog while never clobbering already live-hydrated items
          const backendMap = new Map(res.data!.map((item) => [item.externalId, item]));
          const merged = this.catalog.map((clientItem) => {
            if (this.liveHydratedExternalIds.has(clientItem.externalId)) {
              return clientItem;
            }
            const serverItem = backendMap.get(clientItem.externalId);
            return serverItem
              ? normalizeItem({ ...clientItem, ...serverItem })
              : normalizeItem(clientItem);
          });
          // Also include any items present on the server that weren't in the initial set
          for (const serverItem of res.data!) {
            if (!merged.some((m) => m.externalId === serverItem.externalId)) {
              merged.push(normalizeItem(serverItem));
            }
          }
          this.catalog = merged;
          // Re-apply persisted community review ratings so server static fallback never drops user scores
          this.syncCommunityRatingsFromReviews();
          // Re-apply any already-fetched live items so catalog & search stay identical
          const cachedLive = Object.values(this.liveItemsByExternalId);
          if (cachedLive.length > 0) {
            this.reconcileCatalogWithLiveItems(cachedLive);
          }
          if (this.selectedItem) {
            const refreshed = this.getMediaByExternalId(this.selectedItem.externalId);
            if (refreshed) {
              this.selectedItem = refreshed;
            }
          }
          this.isLoadingCatalog = false;
        });
        return;
      }
      runInAction(() => {
        this.isLoadingCatalog = false;
      });
    } catch {
      runInAction(() => {
        this.isLoadingCatalog = false;
      });
    }
  };

  private applyDomThemeAttributes() {
    if (typeof document !== "undefined") {
      document.body.setAttribute("data-adx-skin", this.activeSkin);
      document.body.setAttribute("data-adx-lite", this.liteMode ? "true" : "false");
    }
  }

  setSkin = (skin: AnimeDexSkinId) => {
    this.activeSkin = skin;
    this.applyDomThemeAttributes();
    try {
      localStorage.setItem("adx_skin", skin);
    } catch {}
  };

  toggleLiteMode = () => {
    this.liteMode = !this.liteMode;
    this.applyDomThemeAttributes();
    try {
      localStorage.setItem("adx_lite", String(this.liteMode));
    } catch {}
  };

  setExplorerViewMode = (mode: ExplorerViewMode) => {
    this.explorerViewMode = mode;
    try {
      localStorage.setItem("adx_view_mode", mode);
    } catch {}
  };

  setShortcutsModalOpen = (open: boolean) => {
    this.shortcutsModalOpen = open;
  };

  setCommunityDrawerOpen = (open: boolean) => {
    this.communityDrawerOpen = open;
  };

  private initDefaultWeights() {
    const defaults: Record<string, number> = {};
    for (const def of RATING_SOURCE_DEFINITIONS) {
      defaults[def.sourceId] = def.defaultWeight;
    }
    this.customWeights = defaults;
  }

  private hydrateFromStorage() {
    try {
      const savedWatchlist = localStorage.getItem("ct_watchlist");
      if (savedWatchlist) {
        this.watchlist = JSON.parse(savedWatchlist);
      }
      const savedReviews = localStorage.getItem("ct_reviews");
      if (savedReviews) {
        this.reviews = JSON.parse(savedReviews);
      }
      const savedLists = localStorage.getItem("ct_lists");
      if (savedLists) {
        this.customLists = JSON.parse(savedLists);
      }
      const savedSkin = localStorage.getItem("adx_skin") as AnimeDexSkinId | null;
      if (savedSkin && ANIMEDEX_SKINS.some((s) => s.id === savedSkin)) {
        this.activeSkin = savedSkin;
      }
      const savedLite = localStorage.getItem("adx_lite");
      if (savedLite === "true" || savedLite === "false") {
        this.liteMode = savedLite === "true";
      }
      const savedView = localStorage.getItem("adx_view_mode") as ExplorerViewMode | null;
      if (savedView && ["grid", "list", "thumbnail"].includes(savedView)) {
        this.explorerViewMode = savedView;
      }
    } catch {
      // Ignore storage errors
    }
    // Re-apply persisted user review ratings onto the catalog immediately on reload
    this.syncCommunityRatingsFromReviews();
  }

  private applyCommunityReviewsToItem = (
    item: AggregatedMediaItem,
    weights?: Record<string, number>,
    serverCommunityOverride?: { score: number; voteCount: number }
  ): AggregatedMediaItem => {
    const matched = this.reviews.filter((rev) =>
      reviewMatchesMediaItem(rev, item)
    );
    const existingCommunity = item.cumulativeRating.sources.find(
      (s) => s.sourceId === "comictraffic_community"
    );

    let nextCommunity: ExternalRatingSource | null = null;
    if (
      serverCommunityOverride &&
      serverCommunityOverride.voteCount >= matched.length &&
      serverCommunityOverride.voteCount > 0
    ) {
      const avg = Math.round(serverCommunityOverride.score * 10) / 10;
      nextCommunity = {
        sourceId: "comictraffic_community",
        sourceName: "ComicTraffic Community",
        category: "ComicCommunity",
        rawScoreDisplay: `${(avg / 10).toFixed(1)} / 10`,
        normalizedScore: avg,
        voteCount: serverCommunityOverride.voteCount,
        defaultWeight: 1.15,
        accentColor: "#a855f7",
      };
    } else if (matched.length > 0) {
      if (existingCommunity && existingCommunity.voteCount > matched.length) {
        nextCommunity = existingCommunity;
      } else {
        const avg =
          Math.round(
            (matched.reduce((acc, r) => acc + r.score, 0) / matched.length) * 10
          ) / 10;
        nextCommunity = {
          sourceId: "comictraffic_community",
          sourceName: "ComicTraffic Community",
          category: "ComicCommunity",
          rawScoreDisplay: `${(avg / 10).toFixed(1)} / 10`,
          normalizedScore: avg,
          voteCount: matched.length,
          defaultWeight: 1.15,
          accentColor: "#a855f7",
        };
      }
    } else if (existingCommunity) {
      nextCommunity = existingCommunity;
    }

    if (!nextCommunity) return item;

    const baseSources = item.cumulativeRating.sources.filter(
      (s) => s.sourceId !== "comictraffic_community"
    );
    const nextSources = [...baseSources, nextCommunity];
    return {
      ...item,
      cumulativeRating: calculateCumulativeRating(nextSources, weights),
    };
  };

  syncCommunityRatingsFromReviews = () => {
    if (this.reviews.length === 0) return;
    const weightsToApply = this.useCustomWeights ? this.customWeights : undefined;

    this.catalog = this.catalog.map((c) =>
      this.applyCommunityReviewsToItem(c, weightsToApply)
    );

    const nextLiveById: Record<string, AggregatedMediaItem> = {};
    for (const [id, liveItem] of Object.entries(this.liveItemsByExternalId)) {
      nextLiveById[id] = this.applyCommunityReviewsToItem(liveItem, weightsToApply);
    }
    this.liveItemsByExternalId = nextLiveById;

    const nextByQuery: Record<string, AggregatedMediaItem[]> = {};
    for (const [qKey, list] of Object.entries(this.liveSearchResultsByQuery)) {
      nextByQuery[qKey] = list.map((it) =>
        this.applyCommunityReviewsToItem(it, weightsToApply)
      );
    }
    this.liveSearchResultsByQuery = nextByQuery;

    const byId = new Map(this.catalog.map((c) => [c.externalId, c]));
    this.watchlist = this.watchlist.map((w) => {
      const synced = this.liveItemsByExternalId[w.externalMediaId] || byId.get(w.externalMediaId);
      return synced
        ? { ...w, cumulativeAverage: synced.cumulativeRating.finalCumulativeAverage }
        : w;
    });

    if (this.selectedItem) {
      const refreshed = this.getMediaByExternalId(this.selectedItem.externalId);
      if (refreshed) {
        this.selectedItem = refreshed;
      } else {
        this.selectedItem = this.applyCommunityReviewsToItem(
          this.selectedItem,
          weightsToApply
        );
      }
    }
  };

  private mergeServerReviews = (serverReviews: UserReviewItem[]) => {
    if (!Array.isArray(serverReviews) || serverReviews.length === 0) return;
    const byId = new Map<string, UserReviewItem>();
    for (const r of serverReviews) {
      byId.set(r.id, r);
    }
    for (const existing of this.reviews) {
      if (byId.has(existing.id)) continue;
      // Avoid duplicating a local optimistic review that was already saved on the server
      const duplicate = serverReviews.some(
        (sr) =>
          sr.externalMediaId === existing.externalMediaId &&
          sr.username.toLowerCase() === existing.username.toLowerCase() &&
          sr.headline.trim() === existing.headline.trim() &&
          sr.reviewText.trim() === existing.reviewText.trim()
      );
      if (!duplicate) {
        byId.set(existing.id, existing);
      }
    }
    this.reviews = Array.from(byId.values()).sort(
      (a, b) => new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime()
    );
    this.syncCommunityRatingsFromReviews();
    this.persistToStorage();
  };

  fetchAllReviews = async () => {
    try {
      const res = await encryptedBackendClient.sendEncryptedGet<any[]>("/reviews");
      if (res.fromBackend && Array.isArray(res.data) && res.data.length > 0) {
        runInAction(() => {
          this.mergeServerReviews(res.data!.map(normalizeServerReview));
        });
      }
    } catch {
      // Best-effort sync
    }
  };

  fetchMediaReviews = async (externalMediaId: string) => {
    const cleanId = String(externalMediaId || "").trim();
    if (!cleanId) return;
    try {
      const res = await encryptedBackendClient.sendEncryptedGet<any[]>(
        `/reviews/${encodeURIComponent(cleanId)}`
      );
      if (res.fromBackend && Array.isArray(res.data) && res.data.length > 0) {
        runInAction(() => {
          this.mergeServerReviews(res.data!.map(normalizeServerReview));
        });
      }
    } catch {
      // Best-effort sync
    }
  };

  syncUserDashboardFromBackend = async (token?: string | null) => {
    const effectiveToken = token ?? readStoredAuthContext().token;
    if (!effectiveToken) return;
    try {
      const res = await encryptedBackendClient.sendEncryptedGet<any>(
        "/dashboard",
        effectiveToken
      );
      if (!res.fromBackend || !res.data) return;

      runInAction(() => {
        if (Array.isArray(res.data.watchlist)) {
          const serverWatchlist = res.data.watchlist.map(normalizeServerWatchlistEntry);
          const mergedByMedia = new Map<string, WatchlistEntry>();
          for (const sw of serverWatchlist) {
            mergedByMedia.set(sw.externalMediaId, sw);
          }
          this.watchlist = Array.from(mergedByMedia.values()).sort(
            (a, b) => new Date(b.updatedAt).getTime() - new Date(a.updatedAt).getTime()
          );
        }

        if (Array.isArray(res.data.recentReviews) && res.data.recentReviews.length > 0) {
          this.mergeServerReviews(res.data.recentReviews.map(normalizeServerReview));
        }

        if (Array.isArray(res.data.customLists)) {
          this.customLists = res.data.customLists.map((l: any) => ({
            id: String(l?.id || `list-${Date.now()}`),
            userId: String(l?.userId || "11111111-1111-1111-1111-111111111111"),
            ownerUsername: String(l?.ownerUsername || "member"),
            name: String(l?.name || ""),
            description: String(l?.description || ""),
            isPublic: Boolean(l?.isPublic ?? true),
            externalMediaIds: Array.isArray(l?.externalMediaIds)
              ? l.externalMediaIds
              : String(l?.externalMediaIdsCsv || "")
                  .split(",")
                  .map((s: string) => s.trim())
                  .filter(Boolean),
            createdAt: l?.createdAt ? String(l.createdAt) : new Date().toISOString(),
          }));
        }

        this.persistToStorage();
      });
    } catch {
      // Best-effort sync
    }
  };

  private persistToStorage() {
    try {
      localStorage.setItem("ct_watchlist", JSON.stringify(this.watchlist));
      localStorage.setItem("ct_reviews", JSON.stringify(this.reviews));
      localStorage.setItem("ct_lists", JSON.stringify(this.customLists));
    } catch {
      // Ignore storage errors
    }
  }

  setCategory = (category: "All" | MediaCategoryType) => {
    this.selectedCategory = category;
  };

  setGenre = (genre: string) => {
    this.selectedGenre = genre;
  };

  private searchDebounceTimer: any = null;
  private liveSearchedTerms = new Set<string>();
  private liveSearchSeq = 0;

  setSearchQuery = (q: string) => {
    // Preserve space between words during active typing while stripping dangerous HTML/XSS
    const cleanQuery = sanitizeUserText(q, 160, false);
    const wasEmpty = !this.searchQuery.trim();
    this.searchQuery = cleanQuery;
    if (this.searchDebounceTimer) {
      clearTimeout(this.searchDebounceTimer);
      this.searchDebounceTimer = null;
    }
    const trimmed = cleanQuery.trim();
    if (trimmed.length > 0 && wasEmpty && this.selectedCategory !== "All") {
      this.selectedCategory = "All";
    }
    if (trimmed.length >= 2) {
      const cacheKey = trimmed.toLowerCase();
      if (!this.liveSearchedTerms.has(cacheKey)) {
        this.isSearchPending = true;
        this.searchDebounceTimer = setTimeout(() => {
          this.searchDebounceTimer = null;
          // Do NOT sync back into searchQuery: the trimmed value would erase a trailing
          // space the user just typed (the cause of the "weird" space-bar behaviour).
          this.executeLiveMultiApiSearch(trimmed, false);
        }, 350);
      } else {
        this.isSearchPending = false;
      }
    } else {
      this.liveSearchSeq++;
      this.isSearchPending = false;
      this.isSearchingLiveApis = false;
    }
  };

  setMinCumulativeScore = (score: number) => {
    this.minCumulativeScore = score;
  };

  setSortBy = (
    sort:
      | "cumulative_desc"
      | "critic_desc"
      | "audience_desc"
      | "comic_desc"
      | "polarizing_desc"
      | "votes_desc"
      | "year_desc"
  ) => {
    this.sortBy = sort;
  };

  get activeSelectedItem(): AggregatedMediaItem | null {
    if (!this.selectedItem) return null;
    return (
      this.getMediaByExternalId(this.selectedItem.externalId) ||
      this.selectedItem
    );
  }

  private mergeLiveSourcesWithCommunity = (
    existingSources: ExternalRatingSource[],
    liveSources: ExternalRatingSource[]
  ): ExternalRatingSource[] => {
    const merged: ExternalRatingSource[] = liveSources.map((s) => ({ ...s }));
    const existingCommunity = existingSources.find(
      (s) => s.sourceId === "comictraffic_community"
    );
    if (
      existingCommunity &&
      !merged.some((s) => s.sourceId === "comictraffic_community")
    ) {
      merged.push({ ...existingCommunity });
    }
    return merged;
  };

  /**
   * Reconciles static/catalog items with freshly fetched live API results by canonical
   * title + mediaType + compatible release year so every section (rows, banner, explorer,
   * details modal, compare arena, and search) displays the exact same Multi-Platform API
   * Rating Breakdown and Final Cumulative Average.
   */
  reconcileCatalogWithLiveItems = (liveItems: AggregatedMediaItem[]) => {
    if (!Array.isArray(liveItems) || liveItems.length === 0) return;
    const weightsToApply = this.useCustomWeights ? this.customWeights : undefined;
    let catalogChanged = false;

    const nextCatalog = this.catalog.map((catItem) => {
      const candidates = liveItems.filter((live) =>
        itemsMatchCanonical(catItem, live)
      );
      if (candidates.length === 0) return catItem;

      // Pick the richest live match (most verified rating sources, then highest vote count)
      candidates.sort((a, b) => {
        const srcDiff =
          b.cumulativeRating.activeSourceCount -
          a.cumulativeRating.activeSourceCount;
        if (srcDiff !== 0) return srcDiff;
        return (
          b.cumulativeRating.totalAggregatedVotes -
          a.cumulativeRating.totalAggregatedVotes
        );
      });
      const bestLive = candidates[0];
      const mergedSources = this.mergeLiveSourcesWithCommunity(
        catItem.cumulativeRating.sources,
        bestLive.cumulativeRating.sources
      );
      const recalculated = calculateCumulativeRating(
        mergedSources,
        weightsToApply
      );
      this.liveHydratedExternalIds.add(catItem.externalId);
      catalogChanged = true;
      return {
        ...catItem,
        cumulativeRating: recalculated,
      };
    });

    if (catalogChanged) {
      this.catalog = nextCatalog;
      const catalogById = new Map(nextCatalog.map((c) => [c.externalId, c]));
      this.watchlist = this.watchlist.map((w) => {
        const synced = catalogById.get(w.externalMediaId);
        return synced
          ? {
              ...w,
              cumulativeAverage: synced.cumulativeRating.finalCumulativeAverage,
            }
          : w;
      });
      if (this.selectedItem) {
        const updatedSelected = this.getMediaByExternalId(
          this.selectedItem.externalId
        );
        if (updatedSelected) {
          this.selectedItem = updatedSelected;
        }
      }
    }
  };

  hydrateItemWithLiveRatings = async (
    item: AggregatedMediaItem | null | undefined
  ) => {
    if (!item || isLiveExternalId(item.externalId)) return;
    if (
      this.liveHydratedExternalIds.has(item.externalId) ||
      this.hydratingInFlight.has(item.externalId)
    ) {
      return;
    }

    // Fast path: reconcile synchronously if a live match is already in memory
    const cachedLive = Object.values(this.liveItemsByExternalId);
    if (cachedLive.some((live) => itemsMatchCanonical(item, live))) {
      runInAction(() => {
        this.reconcileCatalogWithLiveItems(cachedLive);
      });
      return;
    }

    const query = cleanTitleForLiveLookup(item.title);
    if (query.length < 2) return;

    this.hydratingInFlight.add(item.externalId);
    runInAction(() => {
      this.hydratingExternalId = item.externalId;
    });

    try {
      const res = await fetchLiveMediaSnapshot(query);
      runInAction(() => {
        if (!res.failed && !res.fallback && res.items.length > 0) {
          const weightsToApply = this.useCustomWeights
            ? this.customWeights
            : undefined;
          const normalized = res.items.map((live) => ({
            ...live,
            cumulativeRating: calculateCumulativeRating(
              live.cumulativeRating.sources,
              weightsToApply
            ),
          }));
          const nextById = { ...this.liveItemsByExternalId };
          for (const live of normalized) {
            nextById[live.externalId] = live;
          }
          this.liveItemsByExternalId = nextById;
          this.reconcileCatalogWithLiveItems(normalized);
          this.liveHydratedExternalIds.add(item.externalId);
        }
      });
    } finally {
      this.hydratingInFlight.delete(item.externalId);
      runInAction(() => {
        if (this.hydratingExternalId === item.externalId) {
          this.hydratingExternalId = null;
        }
      });
    }
  };

  private triggerAutoHydrate = (item: AggregatedMediaItem | null | undefined) => {
    if (!item || isLiveExternalId(item.externalId)) return;
    // Always perform synchronous reconciliation from in-memory live results first
    const cachedLive = Object.values(this.liveItemsByExternalId);
    if (cachedLive.some((live) => itemsMatchCanonical(item, live))) {
      this.reconcileCatalogWithLiveItems(cachedLive);
      return;
    }
    const isTestEnv =
      typeof import.meta !== "undefined" &&
      (import.meta as any).env?.MODE === "test";
    if (!isTestEnv) {
      void this.hydrateItemWithLiveRatings(item);
    }
  };

  openDetailModal = (item: AggregatedMediaItem) => {
    const resolved = this.getMediaByExternalId(item.externalId) || item;
    const weightsToApply = this.useCustomWeights ? this.customWeights : undefined;
    const enriched = this.applyCommunityReviewsToItem(resolved, weightsToApply);
    this.selectedItem = enriched;
    this.triggerAutoHydrate(enriched);
    if (!isVitestRuntime()) {
      void this.fetchMediaReviews(enriched.externalId);
    }
  };

  closeDetailModal = () => {
    this.selectedItem = null;
  };

  setCompareModalOpen = (open: boolean) => {
    this.compareModalOpen = open;
    if (open) {
      for (const item of this.comparisonItems) {
        this.triggerAutoHydrate(item);
      }
    }
  };

  setWeightsModalOpen = (open: boolean) => {
    this.weightsModalOpen = open;
  };

  setSourceWeight = (sourceId: string, weight: number) => {
    this.customWeights = {
      ...this.customWeights,
      [sourceId]: Math.round(Math.max(0, Math.min(3, weight)) * 100) / 100,
    };
    this.useCustomWeights = true;
    this.recalculateAllCatalogRatings();
  };

  resetSourceWeights = () => {
    this.initDefaultWeights();
    this.useCustomWeights = false;
    this.recalculateAllCatalogRatings();
  };

  recalculateAllCatalogRatings = () => {
    const weightsToApply = this.useCustomWeights ? this.customWeights : undefined;
    const recalc = (item: AggregatedMediaItem): AggregatedMediaItem => ({
      ...item,
      cumulativeRating: calculateCumulativeRating(
        item.cumulativeRating.sources,
        weightsToApply
      ),
    });
    this.catalog = this.catalog.map(recalc);
    const nextLiveById: Record<string, AggregatedMediaItem> = {};
    for (const [id, item] of Object.entries(this.liveItemsByExternalId)) {
      nextLiveById[id] = recalc(item);
    }
    this.liveItemsByExternalId = nextLiveById;
    const nextLiveByQuery: Record<string, AggregatedMediaItem[]> = {};
    for (const [qKey, list] of Object.entries(this.liveSearchResultsByQuery)) {
      nextLiveByQuery[qKey] = list.map(recalc);
    }
    this.liveSearchResultsByQuery = nextLiveByQuery;
    if (this.selectedItem) {
      const updated = this.getMediaByExternalId(this.selectedItem.externalId);
      if (updated) {
        this.selectedItem = updated;
      }
    }
  };

  syncCustomWeightsEncrypted = async () => {
    await encryptedBackendClient.sendEncryptedPost("/media/calculate-custom", {
      externalId: this.selectedItem?.externalId || "comic-watchmen-1986",
      customWeights: this.customWeights,
    });
    runInAction(() => {
      this.encryptionLogs = [...encryptedBackendClient.logs];
    });
  };

  get isSearchInProgress(): boolean {
    return this.isSearchingLiveApis || this.isSearchPending;
  }

  get activeLiveResults(): AggregatedMediaItem[] | null {
    const key = this.searchQuery.trim().toLowerCase();
    if (key.length < 2) return null;
    return Object.prototype.hasOwnProperty.call(this.liveSearchResultsByQuery, key)
      ? this.liveSearchResultsByQuery[key]
      : null;
  }

  get activeSearchMatches(): AggregatedMediaItem[] {
    const activeQuery = this.searchQuery.trim();
    if (!activeQuery) {
      return [...this.catalog];
    }
    const live = this.activeLiveResults;
    if (live !== null) {
      const merged: AggregatedMediaItem[] = [...live];
      const seenIds = new Set(live.map((i) => i.externalId));
      for (const item of this.catalog) {
        if (scoreSearchMatch(item, activeQuery) <= 0) continue;
        if (seenIds.has(item.externalId)) continue;
        if (merged.some((existing) => itemsMatchCanonical(existing, item))) continue;
        seenIds.add(item.externalId);
        merged.push(item);
      }
      return merged;
    }
    return this.catalog.filter((item) => scoreSearchMatch(item, activeQuery) > 0);
  }

  executeLiveMultiApiSearch = async (
    queryText?: string,
    syncToSearchQuery: boolean = true,
    forceRefresh: boolean = false
  ) => {
    const q = (queryText ?? this.searchQuery).trim();
    if (syncToSearchQuery && queryText !== undefined && q !== this.searchQuery) {
      this.searchQuery = q;
    }
    if (q.length < 2) {
      runInAction(() => {
        this.isSearchPending = false;
        this.isSearchingLiveApis = false;
      });
      return;
    }

    const cacheKey = q.toLowerCase();
    if (!forceRefresh && this.liveSearchedTerms.has(cacheKey)) {
      runInAction(() => {
        this.isSearchPending = false;
        this.isSearchingLiveApis = false;
      });
      return;
    }

    const requestSeq = ++this.liveSearchSeq;
    runInAction(() => {
      this.isSearchPending = false;
      this.isSearchingLiveApis = true;
    });
    try {
      const result = await searchLiveMultiApisDetailed(q);
      if (result.aborted) {
        if (requestSeq === this.liveSearchSeq) {
          runInAction(() => {
            this.isSearchingLiveApis = false;
            this.isSearchPending = false;
          });
        }
        return;
      }
      runInAction(() => {
        if (!result.failed) {
          const weightsToApply = this.useCustomWeights
            ? this.customWeights
            : undefined;
          const items = result.items.map((item) => {
            const matchedCatalog = this.catalog.find((c) =>
              itemsMatchCanonical(c, item)
            );
            const sources = matchedCatalog
              ? this.mergeLiveSourcesWithCommunity(
                  matchedCatalog.cumulativeRating.sources,
                  item.cumulativeRating.sources
                )
              : item.cumulativeRating.sources;
            return this.applyCommunityReviewsToItem(
              {
                ...item,
                cumulativeRating: calculateCumulativeRating(
                  sources,
                  weightsToApply
                ),
              },
              weightsToApply
            );
          });
          this.liveSearchedTerms.add(cacheKey);
          this.liveSearchResultsByQuery = {
            ...this.liveSearchResultsByQuery,
            [cacheKey]: items,
          };
          const nextById = { ...this.liveItemsByExternalId };
          for (const item of items) {
            nextById[item.externalId] = item;
          }
          this.liveItemsByExternalId = nextById;
          this.lastSearchUsedFallback = result.fallback;
          if (!result.fallback) {
            this.reconcileCatalogWithLiveItems(items);
          }
        }
        if (requestSeq === this.liveSearchSeq) {
          this.isSearchingLiveApis = false;
          this.isSearchPending = false;
        }
      });
    } catch {
      runInAction(() => {
        if (requestSeq === this.liveSearchSeq) {
          this.isSearchingLiveApis = false;
          this.isSearchPending = false;
        }
      });
    }
  };

  searchSuggestions = (
    term: string,
    limit: number = 12,
    categoryFilter: "All" | MediaCategoryType = "All"
  ): AggregatedMediaItem[] => {
    const clean = term.trim();
    const matchesCategory = (item: AggregatedMediaItem) =>
      categoryFilter === "All" || item.mediaType === categoryFilter;

    if (!clean) {
      if (categoryFilter !== "All") {
        return this.catalog.filter(matchesCategory).slice(0, limit);
      }
      // Return a balanced default mix across all 4 categories so Games, Movies, TV, and Comics
      // are all immediately discoverable in Compare Arena before the user even types.
      const categories: MediaCategoryType[] = [
        "Game",
        "Movie",
        "TvSeries",
        "ComicBook",
      ];
      const perCat = Math.max(1, Math.floor(limit / categories.length));
      const balanced: AggregatedMediaItem[] = [];
      const seenDefault = new Set<string>();
      for (const cat of categories) {
        const picked = this.catalog
          .filter((item) => item.mediaType === cat)
          .slice(0, perCat);
        for (const item of picked) {
          if (!seenDefault.has(item.externalId)) {
            seenDefault.add(item.externalId);
            balanced.push(item);
          }
        }
      }
      for (const item of this.catalog) {
        if (balanced.length >= limit) break;
        if (!seenDefault.has(item.externalId)) {
          seenDefault.add(item.externalId);
          balanced.push(item);
        }
      }
      return balanced.slice(0, limit);
    }

    const key = clean.toLowerCase();
    const liveForQuery = Object.prototype.hasOwnProperty.call(
      this.liveSearchResultsByQuery,
      key
    )
      ? this.liveSearchResultsByQuery[key]
      : [];

    const seen = new Set<string>();
    const pool: AggregatedMediaItem[] = [];
    const pushUnique = (item: AggregatedMediaItem) => {
      if (!matchesCategory(item)) return;
      if (seen.has(item.externalId)) return;
      if (pool.some((existing) => itemsMatchCanonical(existing, item))) return;
      seen.add(item.externalId);
      pool.push(item);
    };

    for (const item of liveForQuery) {
      pushUnique(item);
    }
    for (const item of Object.values(this.liveItemsByExternalId)) {
      if (scoreSearchMatch(item, clean) > 0) {
        pushUnique(item);
      }
    }
    for (const item of this.catalog) {
      if (scoreSearchMatch(item, clean) > 0) {
        pushUnique(item);
      }
    }

    if (liveForQuery.length > 0 && categoryFilter === "All") {
      // Preserve live search relevance first, followed by any matching catalog items (e.g., Games)
      // that live providers didn't return in the top slice.
      const liveIds = new Set(liveForQuery.map((i) => i.externalId));
      const liveSlice = pool.filter((i) => liveIds.has(i.externalId));
      const extraCatalog = pool
        .filter((i) => !liveIds.has(i.externalId))
        .sort(
          (a, b) =>
            scoreSearchMatch(b, clean) - scoreSearchMatch(a, clean) ||
            b.cumulativeRating.finalCumulativeAverage -
              a.cumulativeRating.finalCumulativeAverage
        );
      return [...liveSlice, ...extraCatalog].slice(0, limit);
    }

    const scored = pool.map((item) => ({
      item,
      score: scoreSearchMatch(item, clean),
    }));

    scored.sort((a, b) => {
      if (b.score !== a.score) return b.score - a.score;
      return (
        b.item.cumulativeRating.finalCumulativeAverage -
        a.item.cumulativeRating.finalCumulativeAverage
      );
    });
    return scored.slice(0, limit).map((entry) => entry.item);
  };

  get availableGenres(): string[] {
    const set = new Set<string>(["All"]);
    const live = this.activeLiveResults;
    if (live) {
      for (const item of live) {
        for (const g of item.genres) {
          set.add(g);
        }
      }
    }
    for (const item of this.catalog) {
      for (const g of item.genres) {
        set.add(g);
      }
    }
    return Array.from(set);
  }

  get filteredCatalog(): AggregatedMediaItem[] {
    const activeQuery = this.searchQuery.trim();
    const hasLive = activeQuery.length >= 2 && this.activeLiveResults !== null;
    let list =
      activeQuery.length > 0
        ? [...this.activeSearchMatches]
        : [...this.catalog];

    if (this.selectedCategory !== "All") {
      list = list.filter((i) => i.mediaType === this.selectedCategory);
    }

    if (this.selectedGenre !== "All") {
      const g = this.selectedGenre.toLowerCase();
      list = list.filter((i) =>
        i.genres.some((genre) => genre.toLowerCase() === g)
      );
    }

    if (this.minCumulativeScore > 0) {
      list = list.filter(
        (i) =>
          i.cumulativeRating.finalCumulativeAverage >= this.minCumulativeScore
      );
    }

    switch (this.sortBy) {
      case "critic_desc":
        list.sort(
          (a, b) =>
            b.cumulativeRating.criticConsensusScore -
            a.cumulativeRating.criticConsensusScore
        );
        break;
      case "audience_desc":
        list.sort(
          (a, b) =>
            b.cumulativeRating.audienceConsensusScore -
            a.cumulativeRating.audienceConsensusScore
        );
        break;
      case "comic_desc":
        list.sort(
          (a, b) =>
            b.cumulativeRating.comicCommunityScore -
            a.cumulativeRating.comicCommunityScore
        );
        break;
      case "polarizing_desc":
        list.sort(
          (a, b) =>
            b.cumulativeRating.polarizationIndex -
            a.cumulativeRating.polarizationIndex
        );
        break;
      case "votes_desc":
        list.sort(
          (a, b) =>
            b.cumulativeRating.totalAggregatedVotes -
            a.cumulativeRating.totalAggregatedVotes
        );
        break;
      case "year_desc":
        list.sort((a, b) => b.releaseYear - a.releaseYear);
        break;
      case "cumulative_desc":
      default:
        if (activeQuery.length > 0) {
          list.sort((a, b) => {
            const relDiff =
              scoreSearchMatch(b, activeQuery) - scoreSearchMatch(a, activeQuery);
            if (relDiff !== 0) return relDiff;
            if (hasLive) {
              const voteDiff =
                b.cumulativeRating.totalAggregatedVotes -
                a.cumulativeRating.totalAggregatedVotes;
              if (voteDiff !== 0) return voteDiff;
            }
            return (
              b.cumulativeRating.finalCumulativeAverage -
              a.cumulativeRating.finalCumulativeAverage
            );
          });
        } else {
          list.sort(
            (a, b) =>
              b.cumulativeRating.finalCumulativeAverage -
              a.cumulativeRating.finalCumulativeAverage
          );
        }
        break;
    }

    return list;
  }

  getMediaByExternalId = (id: string): AggregatedMediaItem | null => {
    return (
      this.liveItemsByExternalId[id] ||
      this.catalog.find((c) => c.externalId === id) ||
      null
    );
  };

  get comparisonIds(): string[] {
    return this.comparisonSlots.filter((id): id is string => Boolean(id));
  }

  get comparisonItems(): AggregatedMediaItem[] {
    return this.comparisonIds
      .map((id) => this.getMediaByExternalId(id))
      .filter((x): x is AggregatedMediaItem => Boolean(x));
  }

  getComparisonSlotItem = (slotIndex: number): AggregatedMediaItem | null => {
    if (slotIndex < 0 || slotIndex >= 3) return null;
    const id = this.comparisonSlots[slotIndex];
    if (!id) return null;
    return this.getMediaByExternalId(id);
  };

  setComparisonSlot = (slotIndex: number, externalId: string | null) => {
    if (slotIndex < 0 || slotIndex >= 3) return;
    const nextSlots = [...this.comparisonSlots];
    // Prevent duplicate item across slots
    if (externalId) {
      for (let i = 0; i < 3; i++) {
        if (i !== slotIndex && nextSlots[i] === externalId) {
          nextSlots[i] = null;
        }
      }
    }
    nextSlots[slotIndex] = externalId;
    this.comparisonSlots = nextSlots;
    if (externalId) {
      this.triggerAutoHydrate(this.getMediaByExternalId(externalId));
    }
  };

  toggleComparisonItem = (externalId: string) => {
    const existingIdx = this.comparisonSlots.indexOf(externalId);
    if (existingIdx !== -1) {
      const next = [...this.comparisonSlots];
      next[existingIdx] = null;
      this.comparisonSlots = next;
      return;
    }

    const emptyIdx = this.comparisonSlots.findIndex((s) => s === null);
    if (emptyIdx !== -1) {
      const next = [...this.comparisonSlots];
      next[emptyIdx] = externalId;
      this.comparisonSlots = next;
    } else {
      // Shift into the 3rd slot if all 3 slots are full
      this.comparisonSlots = [
        this.comparisonSlots[1],
        this.comparisonSlots[2],
        externalId,
      ];
    }
    this.triggerAutoHydrate(this.getMediaByExternalId(externalId));
  };

  reviewsForMedia = (externalMediaId: string): UserReviewItem[] => {
    const target = this.getMediaByExternalId(externalMediaId);
    return this.reviews.filter(
      (r) =>
        r.externalMediaId === externalMediaId ||
        (target ? reviewMatchesMediaItem(r, target) : false)
    );
  };

  /** Returns the signed-in user's single published review for a title (IMDb-style), if any. */
  findUserReviewForMedia = (
    externalMediaId: string,
    identity: { userId?: string | null; username?: string | null }
  ): UserReviewItem | null => {
    const uid = String(identity.userId || "").toLowerCase();
    const uname = String(identity.username || "").toLowerCase();
    if (!uid && !uname) return null;
    return (
      this.reviewsForMedia(externalMediaId).find(
        (r) =>
          (uid && String(r.userId).toLowerCase() === uid) ||
          (uname && r.username.toLowerCase() === uname)
      ) || null
    );
  };

  submitReview = async (payload: {
    externalMediaId: string;
    mediaTitle: string;
    mediaType: MediaCategoryType;
    score: number;
    headline: string;
    reviewText: string;
    containsSpoilers: boolean;
    username: string;
    userId?: string;
    token?: string | null;
  }) => {
    const clampedScore = Math.max(0, Math.min(100, Math.round(payload.score)));
    const storedAuth = readStoredAuthContext();
    const effectiveUserId =
      payload.userId || storedAuth.userId || "11111111-1111-1111-1111-111111111111";
    const effectiveToken = payload.token ?? storedAuth.token;

    // One review per user per title: editing replaces the existing review rather than adding a second.
    const existingReview = this.findUserReviewForMedia(payload.externalMediaId, {
      userId: effectiveUserId,
      username: payload.username,
    });

    const optimisticReview: UserReviewItem = {
      id: existingReview?.id || `rev-${Date.now()}`,
      userId: existingReview?.userId || effectiveUserId,
      username: sanitizeUserText(payload.username || "comicwarden", 50),
      externalMediaId: sanitizeUserText(payload.externalMediaId, 120),
      mediaTitle: sanitizeUserText(payload.mediaTitle, 180),
      mediaType: payload.mediaType,
      score: clampedScore,
      headline: sanitizeUserText(payload.headline, 180),
      reviewText: sanitizeUserText(payload.reviewText, 2000),
      containsSpoilers: Boolean(payload.containsSpoilers),
      helpfulVotes: existingReview?.helpfulVotes ?? 1,
      createdAt: existingReview?.createdAt || new Date().toISOString(),
    };

    const res = await encryptedBackendClient.sendEncryptedPost<any, any>(
      "/reviews",
      optimisticReview,
      effectiveToken
    );

    const serverSavedReview =
      res.fromBackend && res.data?.review
        ? normalizeServerReview(res.data.review)
        : null;
    const savedReview: UserReviewItem = serverSavedReview
      ? {
          ...optimisticReview,
          id: serverSavedReview.id,
          userId: serverSavedReview.userId,
          username: serverSavedReview.username || optimisticReview.username,
          score: serverSavedReview.score,
          createdAt: serverSavedReview.createdAt,
          helpfulVotes: serverSavedReview.helpfulVotes ?? optimisticReview.helpfulVotes,
        }
      : optimisticReview;

    const serverCommunityOverride =
      res.fromBackend &&
      typeof res.data?.updatedCommunityScore === "number" &&
      typeof res.data?.updatedCommunityVoteCount === "number" &&
      res.data.updatedCommunityVoteCount > 0
        ? {
            score: res.data.updatedCommunityScore,
            voteCount: res.data.updatedCommunityVoteCount,
          }
        : undefined;

    runInAction(() => {
      // Replace any prior review by the same user for this title (by id or ownership)
      this.reviews = [
        savedReview,
        ...this.reviews.filter(
          (r) =>
            r.id !== savedReview.id &&
            r.id !== optimisticReview.id &&
            !(
              existingReview &&
              r.externalMediaId === existingReview.externalMediaId &&
              String(r.userId).toLowerCase() ===
                String(existingReview.userId).toLowerCase()
            )
        ),
      ];
      this.encryptionLogs = [...encryptedBackendClient.logs];

      const weightsToApply = this.useCustomWeights
        ? this.customWeights
        : undefined;
      const target =
        this.getMediaByExternalId(payload.externalMediaId) ||
        (this.selectedItem &&
        this.selectedItem.externalId === payload.externalMediaId
          ? this.selectedItem
          : null);

      const applyReviewToItem = (
        candidate: AggregatedMediaItem
      ): AggregatedMediaItem =>
        this.applyCommunityReviewsToItem(
          candidate,
          weightsToApply,
          serverCommunityOverride
        );

      if (target) {
        this.catalog = this.catalog.map((c) =>
          c.externalId === target.externalId || itemsMatchCanonical(c, target)
            ? applyReviewToItem(c)
            : c
        );

        const nextLiveById: Record<string, AggregatedMediaItem> = {};
        for (const [id, liveItem] of Object.entries(this.liveItemsByExternalId)) {
          nextLiveById[id] =
            id === target.externalId || itemsMatchCanonical(liveItem, target)
              ? applyReviewToItem(liveItem)
              : liveItem;
        }
        this.liveItemsByExternalId = nextLiveById;

        const nextByQuery: Record<string, AggregatedMediaItem[]> = {};
        for (const [k, list] of Object.entries(this.liveSearchResultsByQuery)) {
          nextByQuery[k] = list.map((it) =>
            it.externalId === target.externalId || itemsMatchCanonical(it, target)
              ? applyReviewToItem(it)
              : it
          );
        }
        this.liveSearchResultsByQuery = nextByQuery;

        if (this.selectedItem) {
          const updatedSel = this.getMediaByExternalId(
            this.selectedItem.externalId
          );
          this.selectedItem = updatedSel
            ? applyReviewToItem(updatedSel)
            : applyReviewToItem(this.selectedItem);
        }

        // Keep watchlist cumulativeAverage synced with the updated title score
        this.watchlist = this.watchlist.map((w) => {
          const synced = this.getMediaByExternalId(w.externalMediaId);
          return synced
            ? {
                ...w,
                cumulativeAverage: synced.cumulativeRating.finalCumulativeAverage,
              }
            : w;
        });
      }

      this.persistToStorage();
    });
  };

  voteReviewHelpful = (reviewId: string) => {
    this.reviews = this.reviews.map((r) =>
      r.id === reviewId ? { ...r, helpfulVotes: r.helpfulVotes + 1 } : r
    );
    this.persistToStorage();
  };

  deleteReview = async (reviewId: string, token?: string | null) => {
    const targetReview = this.reviews.find((r) => r.id === reviewId);
    if (!targetReview) return;

    await encryptedBackendClient.sendEncryptedPost(
      "/reviews/delete",
      { reviewId },
      token
    );

    runInAction(() => {
      this.reviews = this.reviews.filter((r) => r.id !== reviewId);
      const remainingForMedia = this.reviews.filter(
        (r) => r.externalMediaId === targetReview.externalMediaId
      );
      const target = this.getMediaByExternalId(targetReview.externalMediaId);
      if (target) {
        const weightsToApply = this.useCustomWeights
          ? this.customWeights
          : undefined;
        const rebuildWithoutOrWithRemaining = (
          candidate: AggregatedMediaItem
        ): AggregatedMediaItem => {
          const baseSources = candidate.cumulativeRating.sources.filter(
            (s) => s.sourceId !== "comictraffic_community"
          );
          if (remainingForMedia.length > 0) {
            const avg =
              Math.round(
                (remainingForMedia.reduce((acc, r) => acc + r.score, 0) /
                  remainingForMedia.length) *
                  10
              ) / 10;
            baseSources.push({
              sourceId: "comictraffic_community",
              sourceName: "ComicTraffic Community",
              category: "ComicCommunity",
              rawScoreDisplay: `${(avg / 10).toFixed(1)} / 10`,
              normalizedScore: avg,
              voteCount: remainingForMedia.length,
              defaultWeight: 1.15,
              accentColor: "#a855f7",
            });
          }
          return {
            ...candidate,
            cumulativeRating: calculateCumulativeRating(
              baseSources,
              weightsToApply
            ),
          };
        };

        this.catalog = this.catalog.map((c) =>
          c.externalId === target.externalId || itemsMatchCanonical(c, target)
            ? rebuildWithoutOrWithRemaining(c)
            : c
        );

        const nextLiveById: Record<string, AggregatedMediaItem> = {};
        for (const [id, liveItem] of Object.entries(this.liveItemsByExternalId)) {
          nextLiveById[id] =
            id === target.externalId || itemsMatchCanonical(liveItem, target)
              ? rebuildWithoutOrWithRemaining(liveItem)
              : liveItem;
        }
        this.liveItemsByExternalId = nextLiveById;

        if (this.selectedItem) {
          const updatedSel = this.getMediaByExternalId(
            this.selectedItem.externalId
          );
          if (updatedSel) {
            this.selectedItem = updatedSel;
          }
        }
      }

      this.persistToStorage();
    });
  };

  reportReview = async (
    params: {
      reviewId: string;
      externalMediaId: string;
      reason: "Spam" | "Harassment" | "Spoilers" | "CopyrightDMCA" | "Other";
      details?: string;
    },
    token?: string | null
  ) => {
    const cleanDetails = sanitizeUserText(params.details || "", 500);
    await encryptedBackendClient.sendEncryptedPost(
      "/reviews/report",
      {
        reviewId: params.reviewId,
        externalMediaId: params.externalMediaId,
        reason: params.reason,
        details: cleanDetails,
      },
      token
    );

    runInAction(() => {
      if (!this.reportedReviewIds.includes(params.reviewId)) {
        this.reportedReviewIds = [...this.reportedReviewIds, params.reviewId];
      }
      this.encryptionLogs = [...encryptedBackendClient.logs];
    });
  };

  purgeAllPersonalLocalData = (username?: string) => {
    runInAction(() => {
      this.reviews = username
        ? this.reviews.filter(
            (r) => r.username.toLowerCase() !== username.toLowerCase()
          )
        : [];
      this.watchlist = [];
      this.customLists = [];
      this.reportedReviewIds = [];
      this.useCustomWeights = false;
      this.initDefaultWeights();
      try {
        localStorage.removeItem("ct_watchlist");
        localStorage.removeItem("ct_reviews");
        localStorage.removeItem("ct_lists");
      } catch {
        // Ignore storage errors
      }
    });
  };

  upsertWatchlistItem = async (
    item: AggregatedMediaItem,
    status: WatchlistEntry["status"] = "PlanToWatch",
    personalScore?: number | null,
    notes?: string,
    authOptions?: { userId?: string; token?: string | null }
  ) => {
    const storedAuth = readStoredAuthContext();
    const effectiveUserId =
      authOptions?.userId ||
      storedAuth.userId ||
      "11111111-1111-1111-1111-111111111111";
    const effectiveToken = authOptions?.token ?? storedAuth.token;

    const existingIndex = this.watchlist.findIndex(
      (w) => w.externalMediaId === item.externalId
    );

    const entry: WatchlistEntry =
      existingIndex >= 0
        ? {
            ...this.watchlist[existingIndex],
            userId: effectiveUserId,
            status,
            userPersonalScore:
              personalScore !== undefined
                ? personalScore
                : this.watchlist[existingIndex].userPersonalScore,
            notes:
              notes !== undefined ? notes : this.watchlist[existingIndex].notes,
            cumulativeAverage: item.cumulativeRating.finalCumulativeAverage,
            updatedAt: new Date().toISOString(),
          }
        : {
            id: `wl-${Date.now()}`,
            userId: effectiveUserId,
            externalMediaId: item.externalId,
            title: item.title,
            mediaType: item.mediaType,
            posterUrl: item.posterUrl,
            cumulativeAverage: item.cumulativeRating.finalCumulativeAverage,
            userPersonalScore: personalScore ?? null,
            status,
            notes: notes || "",
            updatedAt: new Date().toISOString(),
          };

    const res = await encryptedBackendClient.sendEncryptedPost<any, any>(
      "/dashboard/watchlist",
      entry,
      effectiveToken
    );

    const persistedEntry: WatchlistEntry =
      res.fromBackend && res.data?.id
        ? normalizeServerWatchlistEntry(res.data)
        : entry;

    runInAction(() => {
      if (existingIndex >= 0) {
        const clone = [...this.watchlist];
        clone[existingIndex] = persistedEntry;
        this.watchlist = clone;
      } else {
        this.watchlist = [persistedEntry, ...this.watchlist];
      }
      this.encryptionLogs = [...encryptedBackendClient.logs];
      this.persistToStorage();
    });
  };

  removeWatchlistItem = (externalMediaId: string, token?: string | null) => {
    this.watchlist = this.watchlist.filter(
      (w) => w.externalMediaId !== externalMediaId
    );
    this.persistToStorage();
    if (!isVitestRuntime()) {
      const effectiveToken = token ?? readStoredAuthContext().token;
      void encryptedBackendClient.sendEncryptedPost(
        "/dashboard/watchlist/remove",
        { externalMediaId },
        effectiveToken
      );
    }
  };

  createCustomList = async (
    name: string,
    description: string,
    externalMediaIds: string[],
    ownerUsername: string = "comicwarden",
    authOptions?: { userId?: string; token?: string | null }
  ) => {
    const storedAuth = readStoredAuthContext();
    const effectiveUserId =
      authOptions?.userId ||
      storedAuth.userId ||
      "11111111-1111-1111-1111-111111111111";
    const effectiveToken = authOptions?.token ?? storedAuth.token;

    const newList: CustomListEntry = {
      id: `list-${Date.now()}`,
      userId: effectiveUserId,
      ownerUsername: sanitizeUserText(ownerUsername, 50),
      name: sanitizeUserText(name, 140),
      description: sanitizeUserText(description, 600),
      isPublic: true,
      externalMediaIds: externalMediaIds.slice(0, 50),
      createdAt: new Date().toISOString(),
    };

    const res = await encryptedBackendClient.sendEncryptedPost<any, any>(
      "/dashboard/lists",
      newList,
      effectiveToken
    );

    const savedList: CustomListEntry =
      res.fromBackend && res.data?.id
        ? {
            ...newList,
            id: String(res.data.id),
            userId: String(res.data.userId || effectiveUserId),
            createdAt: res.data.createdAt
              ? String(res.data.createdAt)
              : newList.createdAt,
          }
        : newList;

    runInAction(() => {
      this.customLists = [savedList, ...this.customLists];
      this.encryptionLogs = [...encryptedBackendClient.logs];
      this.persistToStorage();
    });
  };

  get dashboardMetrics() {
    const totalTracked = this.watchlist.length;
    const moviesCount = this.watchlist.filter(
      (w) => w.mediaType === "Movie"
    ).length;
    const tvCount = this.watchlist.filter(
      (w) => w.mediaType === "TvSeries"
    ).length;
    const comicsCount = this.watchlist.filter(
      (w) => w.mediaType === "ComicBook"
    ).length;
    const gamesCount = this.watchlist.filter(
      (w) => w.mediaType === "Game"
    ).length;

    const scored = this.watchlist.filter(
      (w) =>
        typeof w.userPersonalScore === "number" && w.userPersonalScore !== null
    );
    const avgPersonal =
      scored.length > 0
        ? Math.round(
            (scored.reduce((acc, w) => acc + (w.userPersonalScore || 0), 0) /
              scored.length) *
              10
          ) / 10
        : 94.0;

    const avgGlobal =
      totalTracked > 0
        ? Math.round(
            (this.watchlist.reduce((acc, w) => acc + w.cumulativeAverage, 0) /
              totalTracked) *
              10
          ) / 10
        : 91.5;

    const delta = Math.round((avgPersonal - avgGlobal) * 10) / 10;

    return {
      totalTracked,
      moviesCount,
      tvCount,
      comicsCount,
      gamesCount,
      avgPersonal,
      avgGlobal,
      delta,
      totalReviews: this.reviews.length,
      totalLists: this.customLists.length,
    };
  }
}
