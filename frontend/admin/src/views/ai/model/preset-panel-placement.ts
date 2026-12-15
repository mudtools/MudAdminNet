/** 模板助手面板的定位计算（纯函数，便于单测） */

/** 面板基础宽度（像素） */
export const PRESET_PANEL_WIDTH = 400;

/** 面板与抽屉左缘的间距（像素） */
const PANEL_GAP = 2;

/** 左侧剩余空间低于该值时不再硬挤，改为浮在抽屉之上 */
const MIN_SIDE_WIDTH = 320;

export interface PresetPanelPlacement {
  /** 距视口右缘的距离 */
  right: string;
  /** 面板宽度 */
  width: string;
}

/**
 * 找到当前打开的抽屉内容包装节点。
 * 以 antd 实际渲染类名定位，不能依赖自定义 root class（antdv-next 不会把 root-class-name 挂到抽屉根节点）。
 */
export function findOpenDrawerWrapper(
  root: ParentNode = document,
): HTMLElement | undefined {
  const opened = root.querySelectorAll<HTMLElement>(
    '.ant-drawer-open .ant-drawer-content-wrapper',
  );
  if (opened.length > 0) {
    return opened[opened.length - 1];
  }
  const all = root.querySelectorAll<HTMLElement>(
    '.ant-drawer .ant-drawer-content-wrapper',
  );
  return all.length > 0 ? all[all.length - 1] : undefined;
}

/**
 * 按抽屉宽度计算模板助手面板定位。
 * 抽屉开关动画通过 transform 平移，打开瞬间 rect.left 尚在途中，不能作为基准；
 * 抽屉固定贴右且宽度在动画期间不变，据此反推左缘更稳定。
 */
export function resolvePresetPanelPlacementByDrawerWidth(
  viewportWidth: number,
  drawerWidth: number,
): PresetPanelPlacement {
  return resolvePresetPanelPlacement(
    viewportWidth,
    Math.max(0, viewportWidth - drawerWidth),
  );
}

/**
 * 计算模板助手面板定位：默认贴抽屉左缘；左侧空间不足时降级为浮在抽屉之上。
 *
 * @param viewportWidth 视口宽度（通常取 window.innerWidth）
 * @param drawerLeft 抽屉内容区的左边缘横坐标（通常取 getBoundingClientRect().left）
 */
export function resolvePresetPanelPlacement(
  viewportWidth: number,
  drawerLeft: number,
): PresetPanelPlacement {
  const available = Math.max(0, Math.floor(drawerLeft));
  if (available >= MIN_SIDE_WIDTH) {
    return {
      right: `${viewportWidth - drawerLeft + PANEL_GAP}px`,
      width: `${Math.min(PRESET_PANEL_WIDTH, available - PANEL_GAP)}px`,
    };
  }
  return {
    right: '12px',
    width: `${Math.min(PRESET_PANEL_WIDTH, Math.max(viewportWidth - 96, 240))}px`,
  };
}
