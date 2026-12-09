// The addresses of the pages. The server answers each of them (src/CinePosto.Web/Pages): this is the only place where
// the scripts build one, so a change of address is made here and in the page that answers it.

export const homeUrl = () => '/';
export const filmsUrl = () => '/film';
export const filmUrl = (film) => `/film/${encodeURIComponent(film.slug)}`;
/** The film page, scrolled to its showtimes. */
export const showtimesUrl = (film) => `${filmUrl(film)}#orari`;
export const cinemasUrl = () => '/cinema';
export const mapUrl = () => '/cinema?vista=mappa';
export const cinemaUrl = (slug) => `/cinema/${encodeURIComponent(slug)}`;
export const searchUrl = (query) => `/cerca?q=${encodeURIComponent(query)}`;
