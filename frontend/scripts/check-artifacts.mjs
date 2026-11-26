import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

import ts from 'typescript';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const apps = [
  {
    name: 'admin',
    directory: resolve(root, 'admin/dist'),
    base: '/admin/',
    forbidden: ['/biz/', '/m/', '/src/', '/dev-api/'],
  },
  {
    name: 'biz',
    directory: resolve(root, 'home/dist'),
    base: '/biz/',
    forbidden: ['/admin/', '/m/', '/src/', '/dev-api/'],
  },
  {
    name: 'app',
    directory: resolve(root, 'app/dist'),
    base: '/m/',
    forbidden: ['/admin/', '/biz/', '/src/', '/dev-api/'],
  },
];

function walk(directory) {
  if (!existsSync(directory)) return [];
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    const full = resolve(directory, entry.name);
    return entry.isDirectory() ? walk(full) : [full];
  });
}

function findBundleMarkers(file, text, forbidden) {
  const markers = [];
  if (extname(file) === '.js') {
    const source = ts.createSourceFile(
      file,
      text,
      ts.ScriptTarget.Latest,
      true,
      ts.ScriptKind.JS,
    );
    const literalRanges = [];
    function visit(node) {
      if (ts.isStringLiteralLike(node) || ts.isTemplateLiteralToken(node)) {
        literalRanges.push([node.getStart(source), node.end]);
      }
      if (
        (ts.isStringLiteral(node) ||
          ts.isNoSubstitutionTemplateLiteral(node)) &&
        forbidden.some((marker) => node.text.startsWith(marker))
      ) {
        markers.push(node.text);
      }
      ts.forEachChild(node, visit);
    }
    visit(source);

    for (const match of text.matchAll(/sourceMappingURL=/g)) {
      if (
        !literalRanges.some(
          ([start, end]) => match.index >= start && match.index < end,
        )
      ) {
        markers.push('sourceMappingURL');
      }
    }
    return markers;
  }

  const referencePattern = new RegExp(
    `(?:@import\\s+|url\\(\\s*["']?)(${forbidden
      .map((marker) => marker.replaceAll('/', '\\/'))
      .join('|')})`,
    'g',
  );
  for (const match of text.matchAll(referencePattern)) {
    markers.push(match[1]);
  }
  if (/\/\/[#@]\s*sourceMappingURL=|\/\*[#@]\s*sourceMappingURL=/.test(text)) {
    markers.push('sourceMappingURL');
  }
  return markers;
}

const errors = [];
let checked = 0;
for (const app of apps) {
  const indexFile = resolve(app.directory, 'index.html');
  if (!existsSync(indexFile)) continue;
  checked += 1;
  const index = readFileSync(indexFile, 'utf8');
  if (!index.includes(app.base))
    errors.push(`${app.name}/index.html 未使用 base ${app.base}。`);
  const references = [...index.matchAll(/(?:src|href)=["']([^"']+)["']/g)].map(
    (match) => match[1],
  );
  for (const reference of references) {
    if (/^(?:https?:|data:|mailto:|javascript:|#)/.test(reference)) continue;
    for (const marker of app.forbidden) {
      if (reference.startsWith(marker))
        errors.push(`${app.name}/index.html 含跨端引用：${reference}`);
    }
    const localPath = reference.split('?')[0].split('#')[0];
    const file = localPath.startsWith(app.base)
      ? resolve(app.directory, localPath.slice(app.base.length))
      : resolve(dirname(indexFile), localPath.replace(/^\//, ''));
    if (!existsSync(file))
      errors.push(`${app.name}/index.html 引用缺失：${reference}`);
  }
  for (const file of walk(app.directory)) {
    const name = relative(root, file);
    if (['.map', '.ts', '.tsx', '.vue'].includes(extname(file)))
      errors.push(`${name} 不应进入部署产物。`);
    if (
      ![
        '.br',
        '.css',
        '.gif',
        '.gz',
        '.html',
        '.ico',
        '.jpeg',
        '.jpg',
        '.js',
        '.json',
        '.png',
        '.svg',
        '.ttf',
        '.txt',
        '.webmanifest',
        '.webp',
        '.woff',
        '.woff2',
      ].includes(extname(file))
    ) {
      errors.push(`${name} 是未登记的部署产物。`);
    }
    if (extname(file) === '.js' || extname(file) === '.css') {
      const text = readFileSync(file, 'utf8');
      const markers = findBundleMarkers(file, text, app.forbidden);
      if (markers.includes('sourceMappingURL')) {
        errors.push(`${name} 含 sourceMappingURL。`);
      }
      for (const marker of markers.filter(
        (item) => item !== 'sourceMappingURL',
      )) {
        errors.push(`${name} 含跨端路径标记 ${marker}。`);
      }
    }
  }
}
if (checked === 0) {
  console.error('未找到构建产物，请先执行 pnpm build:admin。');
  process.exit(1);
}
if (errors.length > 0) {
  console.error(errors.join('\n'));
  process.exit(1);
}
console.log(
  `构建产物检查通过：${checked} 个 SPA，base、引用与文件类型均符合约束。`,
);
