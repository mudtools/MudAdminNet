import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

import ts from 'typescript';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const appDefinitions = [
  {
    name: 'admin',
    directory: 'admin/dist',
    base: '/admin/',
    forbidden: ['/biz/', '/m/', '/src/', '/dev-api/'],
    // 管理端仅允许携带业务端入口基址，用于一次性票据跳转。
    allowedLiterals: ['/biz/'],
    forbiddenChunkMarkers: [
      '~leave-search~',
      '~leave-modal~',
      '~taskWaiting~',
      '~taskFinish~',
      '~taskCopyList~',
      '~myDocument~',
    ],
    forbiddenContentMarkers: [
      'workflow:start:draft',
      'workflow-leave-index',
      '/task/taskWaiting',
    ],
    required: true,
  },
  {
    name: 'biz',
    directory: 'home/dist',
    base: '/biz/',
    forbidden: ['/admin/', '/m/', '/src/', '/dev-api/'],
    forbiddenChunkMarkers: [
      'vxe-vendor',
      'chart-vendor',
      'form-create-designer',
      'MimicDesigner',
      'ApprovalNodePanel',
      'NodeKindPanel',
      'edit-gen',
    ],
    forbiddenContentMarkers: [
      'workflow/processDefinition/design',
      'workflow/form/design',
      'monitor/scheduler',
      'tool/gen',
      'system/client/index',
      'system/menu/index',
      '安装向导',
    ],
    required: true,
  },
  {
    name: 'app',
    directory: 'app/dist',
    base: '/m/',
    exclude: ['app/dist/app'],
    forbidden: ['/admin/', '/biz/', '/src/', '/dev-api/'],
    forbiddenChunkMarkers: [
      'form-create-designer',
      'MimicDesigner',
      'ApprovalNodePanel',
      'edit-gen',
    ],
    forbiddenContentMarkers: [
      'workflow/processDefinition/design',
      'workflow/form/design',
      'system/menu/index',
      'tool/gen',
    ],
    required: true,
  },
  {
    name: 'app-native',
    directory: 'app/dist/app',
    base: './',
    forbidden: ['/admin/', '/biz/', '/m/', '/src/', '/dev-api/'],
    forbiddenChunkMarkers: [
      'form-create-designer',
      'MimicDesigner',
      'ApprovalNodePanel',
      'edit-gen',
    ],
    forbiddenContentMarkers: [
      'workflow/processDefinition/design',
      'workflow/form/design',
      'system/menu/index',
      'tool/gen',
    ],
    required: true,
  },
];

/**
 * 不参与跨端内容/路径标记扫描的数据型分包前缀。
 *
 * i18n 语言包、菜单种子数据、共享内核与运行时配置会合法携带三端文案、路由常量与基址映射；
 * 真正的页面/路由分包仍会被完整扫描，跨端 chunk 名仍由 forbiddenChunkMarkers 拦截。
 */
const markerScanSkipPatterns = [
  /(?:^|[\\/])(?:config|install|locales|menu|vben-core)-[^/\\]+\.js$/,
];

/**
 * 判断产物文件是否跳过跨端标记扫描。
 * i18n 语言包清单由 import.meta.glob 全量生成，会随构建切分落入任意 chunk，
 * 因此除文件名白名单外，也按内容特征识别（同时包含两种语言的 langs 映射）。
 */
function skipMarkerScan(relativeName, text) {
  if (markerScanSkipPatterns.some((pattern) => pattern.test(relativeName))) {
    return true;
  }
  return Boolean(
    text?.includes('./langs/zh-CN/') && text?.includes('./langs/en-US/'),
  );
}

function walk(directory, excluded = []) {
  if (
    !existsSync(directory) ||
    excluded.some(
      (path) => path === directory || directory.startsWith(`${path}${sep}`),
    )
  ) {
    return [];
  }
  return readdirSync(directory, { withFileTypes: true }).flatMap((entry) => {
    const full = resolve(directory, entry.name);
    return entry.isDirectory() ? walk(full, excluded) : [full];
  });
}

function findBundleMarkers(file, text, forbidden, allowedLiterals = []) {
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
        forbidden.some(
          (marker) =>
            node.text.startsWith(marker) &&
            !allowedLiterals.includes(node.text),
        )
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

export function checkArtifacts(artifactRoot = root) {
  const apps = appDefinitions.map((app) => ({
    ...app,
    directory: resolve(artifactRoot, app.directory),
    exclude: app.exclude?.map((path) => resolve(artifactRoot, path)),
  }));
  const errors = [];
  const expected = apps.length;
  let checked = 0;
  for (const app of apps) {
    const indexFile = resolve(app.directory, 'index.html');
    if (!existsSync(indexFile)) {
      if (app.required) errors.push(`${app.name} 缺少构建产物 index.html。`);
      continue;
    }
    checked += 1;
    const index = readFileSync(indexFile, 'utf8');
    if (!index.includes(app.base))
      errors.push(`${app.name}/index.html 未使用 base ${app.base}。`);
    const references = [
      ...index.matchAll(/(?:src|href)=["']([^"']+)["']/g),
    ].map((match) => match[1]);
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
    for (const file of walk(app.directory, app.exclude)) {
      const name = relative(artifactRoot, file);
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
          // pdfjs-dist worker 以 .mjs 拷贝到产物目录，属受支持的部署资产。
          '.mjs',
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
      for (const marker of app.forbiddenChunkMarkers ?? []) {
        if (name.includes(marker)) {
          errors.push(`${name} 含跨端 chunk 标记 ${marker}。`);
        }
      }
      if (extname(file) === '.js' || extname(file) === '.css') {
        const text = readFileSync(file, 'utf8');
        if (!skipMarkerScan(name, text)) {
          for (const marker of app.forbiddenContentMarkers ?? []) {
            if (text.includes(marker)) {
              errors.push(`${name} 含跨端内容标记 ${marker}。`);
            }
          }
          const markers = findBundleMarkers(
            file,
            text,
            app.forbidden,
            app.allowedLiterals,
          );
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
  }
  if (checked !== expected) {
    errors.push(
      `构建产物不完整：预期检查 ${expected} 个 SPA，实际检查 ${checked} 个。`,
    );
  }
  return { checked, errors, expected };
}

if (
  process.argv[1] &&
  resolve(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  const { checked, errors, expected } = checkArtifacts();
  if (errors.length > 0) {
    console.error(errors.join('\n'));
    process.exitCode = 1;
  } else {
    console.log(
      `构建产物检查通过：${checked}/${expected} 个 SPA，base、引用与文件类型均符合约束。`,
    );
  }
}
