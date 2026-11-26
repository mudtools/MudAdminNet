export function mobileDeepLink(input?: null | string) {
  if (!input) return undefined;
  const value = input.trim();
  if (!value) return undefined;
  let path = value;
  try {
    if (/^[a-z][a-z\d+.-]*:\/\//i.test(value)) {
      const url = new URL(value);
      path = url.hash.includes('/') ? url.hash.slice(1) : url.pathname;
    } else if (value.includes('#')) {
      path = value.slice(value.indexOf('#') + 1);
    } else if (value.includes('?')) {
      path = value.slice(0, value.indexOf('?'));
    }
  } catch {
    return undefined;
  }
  path = path.replace(/^\/?m\//, '/').replace(/^\/+/, '/');
  if (path === '/' || path === '') return '/';
  if (/^\/tasks\/(wait|copy|done)(\/[^/?#]+)?\/?$/.test(path)) return path;
  if (/^\/(messages|profile|devices)\/?$/.test(path)) return path;
  return undefined;
}
