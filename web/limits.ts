// Limits the code enforces. docs/limits.md says why.

/** The largest stored photo, before the build makes smaller copies of it */
export const STORED_PHOTO_BYTES = 400_000;

/** The heaviest a smaller copy may be, for each dot in it. Twelve pictures on a
 * gallery page then stay under 1 MB on a phone, whatever the photos are */
export const COPY_BYTES_PER_DOT = 0.22;

/** Copies with fewer dots than this are light enough to be left alone */
export const SMALL_COPY_DOTS = 100_000;

/** Cakes on one page of the gallery */
export const GALLERY_PAGE = 12;

// The lab test's limits for each page, on Lighthouse's standard phone

/** How long the main content may take to appear (PERF-1) */
export const MAIN_CONTENT_MS = 2500;

/** How far things may move as a page loads (PERF-5) */
export const LAYOUT_SHIFT = 0.1;

/** How long taps may be blocked, in all, while a page loads (PERF-6) */
export const BLOCKING_MS = 200;

/** The most JavaScript a page may be sent, compressed with gzip (PERF-2). The
 * builder page will have its own (PERF-8) */
export const PAGE_SCRIPT_BYTES = 60_000;

/** The speed checks' own time limit, with one page of each kind */
export const SPEED_CHECK_MS = 5 * 60_000;

/** The same with every page, which is run at the end of each iteration */
export const SPEED_EVERY_PAGE_MS = 15 * 60_000;
