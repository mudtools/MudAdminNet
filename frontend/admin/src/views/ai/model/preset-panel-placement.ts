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
