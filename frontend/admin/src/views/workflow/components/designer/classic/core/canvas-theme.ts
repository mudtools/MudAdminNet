import { computed, ref } from 'vue';

import { applyCssVariables, getThemeColors } from './theme-config';

// 模块级单例：设计器与预览共享同一个 isDark，由宿主主题（usePreferences）经 setCanvasDark 注入
const sharedIsDark = ref(false);

/**
 * 画布主题 composable（上游 useDark 的去 iframe 版）：
 * 仅保留 isDark 状态、颜色 SSOT 读取与 LogicFlow 画布主题应用，
 * URL 参数 / 跨框消息协议已移除，暗黑判定由宿主注入。
 */
export function useCanvasTheme() {
  const themeColors = computed(() =>
    getThemeColors(sharedIsDark.value ? 'dark' : 'light'),
  );

  /** 应用/取消暗黑主题到 LogicFlow 画布（背景 + 网格 + 边文字） */
  function applyDarkTheme(lfInstance: any, isDarkMode: boolean) {
    if (!lfInstance) return;
    const colors = getThemeColors(isDarkMode ? 'dark' : 'light');
    lfInstance.graphModel.background = {
      background: colors.bgPage,
    };
    if (lfInstance.graphModel.grid) {
      lfInstance.graphModel.grid.config = {
        ...lfInstance.graphModel.grid.config,
        color: colors.gridColor,
      };
    }
    lfInstance.setTheme({
      snapline: {
        stroke: colors.snaplineStroke,
        strokeWidth: 2,
      },
      nodeText: {
        color: colors.nodeTextColor,
        fill: colors.nodeTextFill,
        fontSize: 13,
        fontWeight: 500,
      },
      edgeText: {
        fontSize: 13,
        strokeWidth: 1,
        background: {
          fill: colors.edgeTextBg,
        },
      },
    });
  }

  return {
    isDark: sharedIsDark,
    themeColors,
    applyDarkTheme,
  };
}

/** 宿主主题入口：同步暗黑标志并刷新 --wf-* CSS 变量（画布/节点样式依赖） */
export function setCanvasDark(isDark: boolean) {
  const mode = isDark ? 'dark' : 'light';
  sharedIsDark.value = isDark;
  applyCssVariables(mode, getThemeColors(mode));
}
