/** PDF 页内命中定位框样式（PRD-25 §4.6.2）。 */
export interface PdfFocusPoint {
  left: number;
  top: number;
}

export interface PdfMarkerStyle {
  height: string;
  left: string;
  top: string;
  width: string;
}

/**
 * 把「左上原点、y 向下」的 OCR 坐标换成 PDF 视口坐标并换算为 CSS 像素框。
 *
 * 坐标系差异是最容易错的一处：PDF 用户空间的 y 从底部向上，
 * 直接按 top 画会跑到镜像位置，因此这里统一翻转纵坐标。
 * 抽成纯函数是为了让换算口径可单测，避免只在组件里目测。
 */
export function resolvePdfMarkerStyle(
  pageHeight: number,
  scale: number,
  point: null | PdfFocusPoint | undefined,
): null | PdfMarkerStyle {
  if (!point) {
    return null;
  }
  const actualScale = scale || 1;
  const size = Math.max(12, 2.2 * actualScale);
  const x = point.left * actualScale;
  const y = (pageHeight - point.top) * actualScale;
  return {
    height: `${size}px`,
    left: `${Math.max(0, x - size / 2)}px`,
    top: `${Math.max(0, y - size / 2)}px`,
    width: `${size}px`,
  };
}
