export function mobileDeepLink(input?: null | string) {
  if (!input) return undefined;
  const value = input.trim();
  if (!value) return undefined;
  let path = value;
  try {
    if (/^[a-z][a-z\d+.-]*:\/\//i.test(value)) {
      const url = new URL(value);
      if (url.hash.includes('/')) {
        path = url.hash.slice(1);
      } else if (url.protocol === 'http:' || url.protocol === 'https:') {
        path = url.pathname;
      } else {
        path = `/${url.host}${url.pathname}`;
      }
    } else if (value.includes('#')) {
      path = value.slice(value.indexOf('#') + 1);
    } else if (value.includes('?')) {
      path = value.slice(0, value.indexOf('?'));
    }
  } catch {
    return undefined;
  }
  path = (path.split('?')[0] ?? '')
    .replace(/^\/?m\//, '/')
    .replace(/^\/+/, '/');
  if (!path) return undefined;
  if (path === '/' || path === '') return '/';
  if (/^\/tasks\/(wait|copy|done)(\/[^/?#]+)?\/?$/.test(path)) return path;
  if (/^\/(messages|profile|devices)\/?$/.test(path)) return path;
  return undefined;
}
