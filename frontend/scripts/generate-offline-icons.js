import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

const workspaceRoot = path.resolve(__dirname, '..');
const projectRoot = path.join(workspaceRoot, 'admin');
const repoRoot = path.resolve(projectRoot, '../..');
const nodeModules = fs.existsSync(path.join(projectRoot, 'node_modules'))
  ? path.join(projectRoot, 'node_modules')
  : path.join(workspaceRoot, 'node_modules');
const iconJsonDir = path.join(nodeModules, '@iconify/json/json');

/**
 * 手工补充：运行时拼接、或扫描规则覆盖不到的图标。
 * 常规图标由下方扫描自动收集，无需在此重复登记。
 */
const manualIconList = [
  'lucide:table',
  'lucide:book-open-text',
  'lucide:copyright',
  'arcticons:openai-chatgpt',
  'ep:fold',
];

/**
 * 扫描范围：
 * - 后端种子与模块的菜单/按钮图标（C# 字符串字面量）
 * - 前端源码中的路由 meta、菜单表单提示、组件内置图标
 * 只收集本机 @iconify/json 中真实存在的图标集，避免把 svg:/http: 之类误当图标。
 */
const sourceRoots = [
  // 后端核心/模块/执行端：菜单图标分别由 InstallSeedData 与各模块 contributor 声明
  // 目录需与 backend/AGENTS.md 的仓库地图一致（framework/hosts/modules/workers），
  // 目录写错时脚本只会打印 warning 后跳过，表现为新加的菜单图标不显示。
  { dir: path.join(repoRoot, 'backend', 'framework'), extensions: ['.cs'] },
  { dir: path.join(repoRoot, 'backend', 'hosts'), extensions: ['.cs'] },
  { dir: path.join(repoRoot, 'backend', 'modules'), extensions: ['.cs'] },
  { dir: path.join(repoRoot, 'backend', 'workers'), extensions: ['.cs'] },
  {
    dir: path.join(projectRoot, 'src'),
    extensions: ['.ts', '.tsx', '.vue', '.json'],
  },
  // 业务端静态路由（dashboard/messages 等）的菜单图标同样走离线 Iconify
  {
    dir: path.join(workspaceRoot, 'home', 'src'),
    extensions: ['.ts', '.tsx', '.vue', '.json'],
  },
  {
    dir: path.join(workspaceRoot, 'packages'),
    extensions: ['.ts', '.tsx', '.vue', '.json'],
  },
];

const iconPattern =
  /(['"])([a-z0-9]+(?:-[a-z0-9]+)*):([a-z0-9]+(?:-[a-z0-9]+)*)\1/g;

const collected = new Set(manualIconList);

function collectFromFile(filePath) {
  const content = fs.readFileSync(filePath, 'utf8');
  for (const match of content.matchAll(iconPattern)) {
    const iconName = `${match[2]}:${match[3]}`;
    // 排除 svg:xxx（本地 SVG）与 @iconify/json 未收录的图标集
    if (match[2] === 'svg' || !iconSetExists(match[2])) {
      continue;
    }
    collected.add(iconName);
  }
}

function collectFromDirectory(dir, extensions) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const entryPath = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      if (
        entry.name === 'node_modules' ||
        entry.name === 'bin' ||
        entry.name === 'obj'
      ) {
        continue;
      }
      collectFromDirectory(entryPath, extensions);
      continue;
    }
    if (extensions.includes(path.extname(entry.name))) {
      collectFromFile(entryPath);
    }
  }
}

function iconSetExists(prefix) {
  return fs.existsSync(path.join(iconJsonDir, `${prefix}.json`));
}

// Helper to find icon data
function getIconData(prefix, name) {
  const jsonPath = path.join(iconJsonDir, `${prefix}.json`);
  if (!fs.existsSync(jsonPath)) {
    console.warn(`Warning: Icon set ${prefix} not found at ${jsonPath}`);
    return null;
  }

  const content = fs.readFileSync(jsonPath, 'utf8');
  const data = JSON.parse(content);

  if (data.icons[name]) {
    return {
      ...data.icons[name],
      width: data.icons[name].width || data.width || 24,
      height: data.icons[name].height || data.height || 24,
    };
  }

  if (data.aliases && data.aliases[name]) {
    const alias = data.aliases[name];
    const parentName = alias.parent;
    const parentData = getIconData(prefix, parentName);
    if (parentData) {
      return {
        ...parentData,
        ...alias,
        // Remove alias specific fields if not needed, but they overwrite parent
      };
    }
  }

  console.warn(`Warning: Icon ${name} not found in ${prefix}`);
  return null;
}

sourceRoots.forEach(({ dir, extensions }) => {
  if (!fs.existsSync(dir)) {
    console.warn(`Warning: source root not found: ${dir}`);
    return;
  }
  collectFromDirectory(dir, extensions);
});

const outputLines = [
  '// 该文件由脚本 generate-offline-icons.js 生成 ，不要手动修改',
  '// 该文件由脚本 generate-offline-icons.js 生成 ，不要手动修改',
  '// 该文件由脚本 generate-offline-icons.js 生成 ，不要手动修改',
  "import { addIcon } from '@iconify/vue/offline';",
  '',
];

// 排序保证生成结果稳定，避免 diff 抖动
const uniqueIcons = [...collected].sort();

uniqueIcons.forEach((iconStr) => {
  const [prefix, ...nameParts] = iconStr.split(':');
  const name = nameParts.join(':'); // In case name has colons, though unlikely in Iconify

  if (!prefix || !name) {
    console.warn(`Invalid icon format: ${iconStr}`);
    return;
  }

  const iconData = getIconData(prefix, name);
  if (iconData) {
    // Clean up data to be minimal
    const cleanData = {
      body: iconData.body,
      width: iconData.width,
      height: iconData.height,
      left: iconData.left,
      top: iconData.top,
      hFlip: iconData.hFlip,
      vFlip: iconData.vFlip,
      rotate: iconData.rotate,
    };
    // Remove undefined keys
    Object.keys(cleanData).forEach(
      (key) => cleanData[key] === undefined && delete cleanData[key],
    );

    outputLines.push(`addIcon('${iconStr}', ${JSON.stringify(cleanData)});`);
  }
});

const outputPath = path.join(
  workspaceRoot,
  'packages/ui/src/icons/iconify-offline',
  'offline-icons.ts',
);
const output = `${outputLines.join('\n')}\n`;

if (process.argv.includes('--check')) {
  // 兼容 Windows 检出的 CRLF，避免把换行差异误判为图标过期
  const current = fs.existsSync(outputPath)
    ? fs.readFileSync(outputPath, 'utf8').replaceAll('\r\n', '\n')
    : undefined;

  if (current !== output) {
    console.error(
      '离线图标已过期，请先运行 pnpm generate-offline-icons 并提交生成结果。',
    );
    process.exitCode = 1;
  } else {
    console.log(`离线图标已同步，共 ${uniqueIcons.length} 个图标。`);
  }
} else {
  fs.writeFileSync(outputPath, output);
  console.log(
    `Successfully generated ${outputPath} with ${uniqueIcons.length} icons`,
  );
}
