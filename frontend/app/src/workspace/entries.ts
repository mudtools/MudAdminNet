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
  /** Vant 图标名（后端菜单图标是 iconify 命名，无法直接复用） */
  color: string;
  icon: string;
  /** 入口展示名（取后台菜单名，支持运维改名） */
  title: string;
  to: RouteLocationRaw;
}

interface EntryDefinition {
  color: string;
  icon: string;
  params?: Record<string, string>;
  routeName: string;
}

/**
 * 后端菜单 component → APP 平台页面映射。
 * 未登记的后端菜单不会出现在宫格，只有已发布的 APP 页面才建立映射。
 */
const ENTRY_DEFINITIONS: Record<string, EntryDefinition> = {
  // 文档中心（业务域菜单 document/list/index；PC 端同一组件，APP 走 /documents 独立视图）
  'document/list/index': {
    color: '#1989fa',
    icon: 'description-o',
    routeName: 'documents',
  },
  // AI 对话（业务域菜单 ai/dialog/index；PC 端同一组件，APP 走 /ai 独立视图）
  'ai/dialog/index': {
    color: '#7c3aed',
    icon: 'chat-o',
    routeName: 'ai',
  },
  // AI 知识库（业务域菜单 ai/knowledge/index；APP 走只读浏览页）
  'ai/knowledge/index': {
    color: '#0f766e',
    icon: 'bookmark-o',
    routeName: 'knowledge',
  },
  'workflow/start/index': {
    color: '#1989fa',
    icon: 'plus-o',
    routeName: 'start',
  },
  'workflow/task/taskCopyList': {
    color: '#7235dd',
    icon: 'description-o',
    params: { kind: 'copy' },
    routeName: 'tasks',
  },
  'workflow/task/taskFinish': {
    color: '#07c160',
    icon: 'passed',
    params: { kind: 'done' },
    routeName: 'tasks',
  },
  'workflow/task/taskWaiting': {
    color: '#1989fa',
    icon: 'todo-list-o',
    params: { kind: 'wait' },
    routeName: 'tasks',
  },
};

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

/** 后端菜单是否映射到 APP 页面（深链与入口共用同一张映射表） */
export function isMappedComponent(component: string) {
  return Boolean(ENTRY_DEFINITIONS[component]);
}
