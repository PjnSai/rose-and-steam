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
