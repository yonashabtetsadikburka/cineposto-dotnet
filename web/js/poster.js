// A poster fills its 2:3 frame, cropped (object-fit: cover), only when it is upright. A missing, broken or landscape
// image is never stretched nor shown with empty bands: it becomes the placeholder "Locandina non disponibile", copied
// from the template that the layout draws in the language of the page. The API does not give the shape, so it is read
// from the loaded image.

/** True when an image of this size can fill a poster frame: it is taller than wide. */
export function isUpright(width, height) {
  return width > 0 && height > width;
}

/** Puts the placeholder of the layout in the place of an image. */
export function replaceWithPlaceholder(image, doc = document) {
  const template = doc.getElementById('posterPlaceholder');
  const placeholder = template?.content?.firstElementChild?.cloneNode(true);
  if (placeholder) image.replaceWith(placeholder);
}

/** Applies the rule to every image marked with data-poster below `root`, now or when it has loaded. */
export function bindPosterFit(root) {
  for (const image of root.querySelectorAll('img[data-poster]')) {
    const apply = () => { if (!isUpright(image.naturalWidth, image.naturalHeight)) replaceWithPlaceholder(image); };
    if (image.complete && image.naturalWidth) apply();
    else image.addEventListener('load', apply, { once: true });
  }
}
