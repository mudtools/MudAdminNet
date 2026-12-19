import type { RouteMenu } from '@mud/contracts';

import type { RouteLocationRaw } from 'vue-router';

/**
 * APP 首页工作区入口（由角色授权 + 菜单 mobile 标记驱动）。
 *
 * 为什么不做动态路由：原生 App 新增页面必须发版，把后端菜单 path 直接注册成路由没有收益，
 * 反而要维护一层"后端 component → APP 页面"的脆弱映射。这里只把已授权菜单映射成
 * **平台页面的入口**，路由表保持静态（见 router/index.ts）。
 */

export interface WorkspaceEntry {
  /**
   * 图标色：**只能是 `--mud-*` 令牌引用**（如 `var(--mud-color-primary)`）。
   *
   * 禁止写死 hex：品牌色会在运行时被皮肤偏好覆盖，写死会让首页宫格与主题脱节；
   * 暗色下未覆盖的扩展色也必须跟着令牌走。
   */
  color: string;
  /** Vant 图标名（后端菜单图标是 iconify 命名，无法直接复用） */
  icon: string;
  /** 入口展示名（取后台菜单名，支持运维改名） */
  title: string;
  to: RouteLocationRaw;
}

interface EntryDefinition {
  color: string;
  icon: string;
  params?: Record<string, string>;
  /** APP 路由 path：深链白名单按它判定可直达的页面 */
  path: string;
  routeName: string;
  /** 是否允许外部深链直达；设为 false 的页面只能从首页宫格进入 */
  deepLink?: boolean;
  /** 站内信/推送里落库的 PC 菜单路径别名（同一页面的其他写法） */
  aliases?: string[];
}

/**
 * 后端菜单 component → APP 平台页面映射。
 * 未登记的后端菜单不会出现在宫格，只有已发布的 APP 页面才建立映射。
 * 这张表同时是深链白名单的唯一真相源（见 `resolveMobileDeepLinkPath`）。
 */
const ENTRY_DEFINITIONS: Record<string, EntryDefinition> = {
  // 文档中心（业务域菜单 document/list/index；PC 端同一组件，APP 走 /documents 独立视图）
  'document/list/index': {
    color: 'var(--mud-color-teal)',
    deepLink: false,
    icon: 'description-o',
    path: '/documents',
    routeName: 'documents',
  },
  // AI 对话（业务域菜单 ai/dialog/index；PC 端同一组件，APP 走 /ai 独立视图）
  'ai/dialog/index': {
    aliases: ['/ai/assistant/index', '/ai/dialog/index', '/assistant'],
    color: 'var(--mud-color-purple)',
    icon: 'chat-o',
    path: '/ai',
    routeName: 'ai',
  },
  // AI 知识库（业务域菜单 ai/knowledge/index；APP 走只读浏览页）
  'ai/knowledge/index': {
    color: 'var(--mud-color-pink)',
    deepLink: false,
    icon: 'bookmark-o',
    path: '/knowledge',
    routeName: 'knowledge',
  },
  'workflow/start/index': {
    aliases: ['/workflow/task/start'],
    color: 'var(--mud-color-cyan)',
    icon: 'plus-o',
    path: '/start',
    routeName: 'start',
  },
  'workflow/task/taskCopyList': {
    aliases: ['/workflow/task/taskCopyList'],
    color: 'var(--mud-color-orange)',
    icon: 'description-o',
    params: { kind: 'copy' },
    path: '/tasks/copy',
    routeName: 'tasks',
  },
  'workflow/task/taskFinish': {
    aliases: ['/workflow/task/taskFinish'],
    color: 'var(--mud-color-success)',
    icon: 'passed',
    params: { kind: 'done' },
    path: '/tasks/done',
    routeName: 'tasks',
  },
  'workflow/task/taskWaiting': {
    aliases: ['/workflow/task/taskWaiting'],
    color: 'var(--mud-color-primary)',
    icon: 'todo-list-o',
    params: { kind: 'wait' },
    path: '/tasks/wait',
    routeName: 'tasks',
  },
};

/** 不带后端菜单入口、但允许深链直达的平台常驻页 */
const PLATFORM_PAGE_PATHS = ['/messages', '/profile', '/devices'];

const DEEP_LINK_ALIASES: Record<string, string> = Object.fromEntries(
  Object.values(ENTRY_DEFINITIONS).flatMap((definition) =>
    (definition.aliases ?? []).map((alias) => [alias, definition.path]),
  ),
);

const TASK_KINDS = Object.values(ENTRY_DEFINITIONS)
  .map((definition) => definition.params?.kind)
  .filter((kind): kind is string => Boolean(kind));

const STATIC_DEEP_LINK_PATHS = new Set<string>([
  ...PLATFORM_PAGE_PATHS,
  ...Object.values(ENTRY_DEFINITIONS)
    .filter((definition) => definition.deepLink !== false)
    .filter((definition) => !definition.params?.kind)
    .map((definition) => definition.path),
]);

const TASK_DEEP_LINK_PATH = new RegExp(
  `^/tasks/(?:${TASK_KINDS.join('|')})(?:/[^/?#]+)?$`,
);

/** 深度遍历路由树（后端已按 Mobile 剪枝，顺序即菜单维护顺序） */
function flattenMenus(list: RouteMenu[], into: RouteMenu[] = []): RouteMenu[] {
  for (const menu of list) {
    if (menu.children?.length) {
      flattenMenus(menu.children, into);
    } else {
      into.push(menu);
    }
  }
  return into;
}

/**
 * 路由菜单 → 首页宫格入口。
 * 只保留已映射且未重复的入口（同一页面可能被多个菜单指向，例如待办在两处配置）。
 */
export function mapWorkspaceEntries(
  routers: RouteMenu[],
  warn: (message: string) => void = () => {},
): WorkspaceEntry[] {
  const entries: WorkspaceEntry[] = [];
  const usedRoutes = new Set<string>();

  for (const menu of flattenMenus(routers)) {
    if (menu.mobile !== true) {
      continue;
    }
    const key = menu.component ?? '';
    const definition = ENTRY_DEFINITIONS[key];
    if (!definition) {
      // i18n-ignore 开发期诊断日志，仅输出到控制台
      warn(`APP 入口未映射组件：${key || menu.path}`);
      continue;
    }
    const routeKey = `${definition.routeName}:${definition.params?.kind ?? ''}`;
    if (usedRoutes.has(routeKey)) {
      continue;
    }
    usedRoutes.add(routeKey);
    entries.push({
      color: definition.color,
      icon: definition.icon,
      title: menu.meta?.title || definition.icon,
      to: { name: definition.routeName, params: definition.params },
    });
  }

  return entries;
}

/**
 * 深链白名单解析：先把 PC 菜单路径换成 APP 路由，再判定是否属于已发布页面。
 * 未命中的返回 undefined，由调用方提示「当前端不可打开」，避免点开空白页。
 */
export function resolveMobileDeepLinkPath(input: string): string | undefined {
  const path = DEEP_LINK_ALIASES[input] ?? input;
  if (STATIC_DEEP_LINK_PATHS.has(path)) {
    return path;
  }
  if (TASK_DEEP_LINK_PATH.test(path)) {
    return path;
  }
  return undefined;
}
