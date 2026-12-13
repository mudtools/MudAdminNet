import type { MenuOption } from '@/api/system/menu/model';
import type { MenuDomain } from '@mud/foundation';

/** 单个域的授权输入：树 + 当前勾选 */
export interface EffectiveDomainInput {
  checkedKeys: (number | string)[];
  domain: MenuDomain;
  menus: MenuOption[];
}

/** 有效权限条目（菜单/目录或按钮） */
export interface EffectiveItem {
  /** 是否为依赖自动补齐（未显式勾选） */
  auto: boolean;
  id: number | string;
  label: string;
  perms?: string;
}

/** 按模块（一级菜单）分组 */
export interface EffectiveGroup {
  buttons: EffectiveItem[];
  domain: MenuDomain;
  menus: EffectiveItem[];
  module: string;
}

export interface EffectivePermissionsResult {
  /** 自动补齐明细：补出的权限码 ← 触发它的父码 */
  autoAdded: { code: string; source: string }[];
  dataScope: string;
  /** 自定义数据权限的部门数量 */
  deptCount: number;
  groups: EffectiveGroup[];
}

interface IndexedNode {
  isButton: boolean;
  item: EffectiveItem;
  module: string;
}

interface ModuleBucket {
  buttons: EffectiveItem[];
  menuIds: Set<number | string>;
  menus: EffectiveItem[];
}

/**
 * 计算角色"有效权限"预览（纯函数，不做任何请求）：
 * - 输入两个域的授权树与勾选集合，按模块（一级菜单）分组列出菜单与按钮；
 * - 按依赖目录展开只读补齐码，命中本域按钮的标记 `auto=true`；
 * - 输出数据范围摘要。
 *
 * 与后端同语义：依赖只在同域内生效，展开结果与 `LoginUserBuilder` 一致；
 * 这里只是预览，不落库、不改勾选。
 */
export function buildEffectivePermissions(input: {
  dataScope?: string;
  dependencies: Readonly<Record<string, readonly string[]>>;
  deptIds: (number | string)[];
  domains: EffectiveDomainInput[];
}): EffectivePermissionsResult {
  const groups: EffectiveGroup[] = [];
  const autoAdded: { code: string; source: string }[] = [];

  for (const domainInput of input.domains) {
    if (domainInput.checkedKeys.length === 0) {
      continue;
    }

    const nodes = new Map<number | string, IndexedNode>();
    const byPerms = new Map<string, IndexedNode>();
    indexTree(domainInput.menus, '', nodes, byPerms);

    const buckets = new Map<string, ModuleBucket>();
    const buttonIds = new Set<number | string>();
    const codes = new Set<string>();

    domainInput.checkedKeys.forEach((id) => {
      const node = nodes.get(id);
      if (!node) {
        return;
      }
      if (node.isButton) {
        if (buttonIds.has(id)) {
          return;
        }
        buttonIds.add(id);
        bucketOf(buckets, node.module).buttons.push(node.item);
        if (node.item.perms) {
          codes.add(node.item.perms);
        }
        return;
      }
      const bucket = bucketOf(buckets, node.module);
      if (!bucket.menuIds.has(id)) {
        bucket.menuIds.add(id);
        bucket.menus.push(node.item);
      }
      // 与后端 GetMenuPermsAsync 同口径：勾选的菜单/目录自身带权限码时同样参与依赖展开
      if (node.item.perms) {
        codes.add(node.item.perms);
      }
    });

    // 依赖闭包：同域反查按钮，未显式勾选的标记为自动补齐
    const pending = [...codes];
    const seen = new Set(codes);
    while (pending.length > 0) {
      const source = pending.shift() as string;
      for (const dependency of input.dependencies[source] ?? []) {
        if (seen.has(dependency)) {
          continue;
        }
        seen.add(dependency);
        const node = byPerms.get(dependency);
        if (!node) {
          // 目标不在本域树内：契约测试保证种子自洽，预览侧不制造噪音
          continue;
        }
        autoAdded.push({ code: dependency, source });
        if (!buttonIds.has(node.item.id)) {
          buttonIds.add(node.item.id);
          bucketOf(buckets, node.module).buttons.push({
            ...node.item,
            auto: true,
          });
        }
        pending.push(dependency);
      }
    }

    buckets.forEach((bucket, module) => {
      groups.push({
        buttons: sortItems(bucket.buttons),
        domain: domainInput.domain,
        menus: sortItems(bucket.menus),
        module,
      });
    });
  }

  return {
    autoAdded,
    dataScope: input.dataScope ?? '1',
    deptCount: input.deptIds.length,
    groups,
  };
}

function indexTree(
  menus: MenuOption[],
  parentModule: string,
  nodes: Map<number | string, IndexedNode>,
  byPerms: Map<string, IndexedNode>,
) {
  menus.forEach((menu) => {
    const label = String(menu.label ?? '');
    // 一级节点即模块名，子节点沿用父模块
    const module = parentModule || label;
    const item: EffectiveItem = {
      auto: false,
      id: menu.id,
      label,
      perms: menu.perms || undefined,
    };
    const node: IndexedNode = {
      isButton: menu.menuType === 'F' && item.perms !== undefined,
      item,
      module,
    };
    nodes.set(menu.id, node);
    if (node.isButton && item.perms) {
      byPerms.set(item.perms, node);
    }
    if (menu.children && menu.children.length > 0) {
      indexTree(menu.children, module, nodes, byPerms);
    }
  });
}

function bucketOf(buckets: Map<string, ModuleBucket>, module: string) {
  let bucket = buckets.get(module);
  if (!bucket) {
    bucket = { buttons: [], menuIds: new Set(), menus: [] };
    buckets.set(module, bucket);
  }
  return bucket;
}

function sortItems(items: EffectiveItem[]) {
  return [...items].sort((left, right) =>
    String(left.id).localeCompare(String(right.id), 'en', { numeric: true }),
  );
}
