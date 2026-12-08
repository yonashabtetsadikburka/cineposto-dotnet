// How a poster fills its 2:3 frame. It is cropped only when its real shape is within 10% of 2:3. Any other
// shape is shown whole on the frame color, so the text printed on it is never cut. The API does not give the
// shape, so it is read from the loaded image.

export const POSTER_RATIO = 2 / 3;
export const POSTER_TOLERANCE = 0.1;

export function fitsCover(width, height) {
  if (!(width > 0 && height > 0)) return false;
  // The tiny margin keeps a shape exactly on the limit inside it, whatever the rounding.
  return Math.abs(width / height / POSTER_RATIO - 1) <= POSTER_TOLERANCE + 1e-9;
}

/** Applies the rule to every image marked with data-poster below `root`, now or when it has loaded. */
export function bindPosterFit(root) {
  for (const image of root.querySelectorAll('img[data-poster]')) {
    const apply = () => image.classList.toggle('fit-cover', fitsCover(image.naturalWidth, image.naturalHeight));
    if (image.complete && image.naturalWidth) apply();
    else image.addEventListener('load', apply, { once: true });
  }
}
