/**
 * OCR 校对画布几何工具：显示 pt 框与 CSS 百分比、像素拖拽换算、并集与补录默认框。
 * 纯函数，不含 Vue 运行时依赖，便于单测覆盖。
 */

/** 显示 pt 坐标框（左上角原点），与后端行快照同口径 */
export interface ProofreadBox {
  left: number;
  top: number;
  right: number;
  bottom: number;
}

/** 绝对定位用的百分比样式（相对页图容器） */
export interface ProofreadBoxStyle {
  left: string;
  top: string;
  width: string;
  height: string;
}

const PT_PERCENT = 100;

function toPercent(value: number, total: number) {
  if (!(total > 0)) {
    return '0%';
  }
  const clamped = Math.min(Math.max(value, 0), total);
  return `${((clamped / total) * PT_PERCENT).toFixed(4)}%`;
}

/** 显示 pt 框转行内样式字符串（Vue style 绑定 string 分支，避开 CSSProperties 索引签名约束） */
export function boxToStyleString(
  box: ProofreadBox,
  pageWidth: number,
  pageHeight: number,
) {
  const style = boxToPercentStyle(box, pageWidth, pageHeight);
  return `left:${style.left};top:${style.top};width:${style.width};height:${style.height}`;
}

/** 显示 pt 框转容器百分比样式；负宽高（非法框）按 0 处理 */
export function boxToPercentStyle(
  box: ProofreadBox,
  pageWidth: number,
  pageHeight: number,
): ProofreadBoxStyle {
  const width = Math.max(0, box.right - box.left);
  const height = Math.max(0, box.bottom - box.top);
  return {
    left: toPercent(box.left, pageWidth),
    top: toPercent(box.top, pageHeight),
    width: toPercent(width, pageWidth),
    height: toPercent(height, pageHeight),
  };
}

/**
 * 指针拖拽的像素矩形换算成显示 pt 框。
 * 以页图渲染后实测矩形（getBoundingClientRect）为基准等比缩放，天然兼容缩放与偏移。
 */
export function pixelRectToBox(
  rect: { height: number; width: number; x: number; y: number },
  imageRect: { height: number; width: number },
  pageWidth: number,
  pageHeight: number,
): ProofreadBox {
  const scaleX = imageRect.width > 0 ? pageWidth / imageRect.width : 0;
  const scaleY = imageRect.height > 0 ? pageHeight / imageRect.height : 0;
  const clamp = (value: number, max: number) =>
    Math.min(Math.max(value, 0), Math.max(max, 0));
  const left = clamp(rect.x * scaleX, pageWidth);
  const right = clamp((rect.x + rect.width) * scaleX, pageWidth);
  return {
    left,
    top: clamp(rect.y * scaleY, pageHeight),
    right,
    bottom: clamp((rect.y + rect.height) * scaleY, pageHeight),
  };
}

/** 两框几何并集；任一为空返回另一个；都为空返回 null */
export function unionBox(
  first?: null | ProofreadBox,
  second?: null | ProofreadBox,
): null | ProofreadBox {
  if (!first) {
    return second ?? null;
  }
  if (!second) {
    return first;
  }
  return {
    left: Math.min(first.left, second.left),
    top: Math.min(first.top, second.top),
    right: Math.max(first.right, second.right),
    bottom: Math.max(first.bottom, second.bottom),
  };
}

/** 合并文本：两端先 trim；两侧末/首字符均为 ASCII 字母数字时补一个空格，否则直连 */
export function joinLineText(left: string, right: string) {
  const head = left.trim();
  const tail = right.trim();
  if (!head) {
    return tail;
  }
  if (!tail) {
    return head;
  }
  const needSpace =
    /[A-Za-z0-9]/.test(head.charAt(head.length - 1)) &&
    /[A-Za-z0-9]/.test(tail.charAt(0));
  return needSpace ? `${head} ${tail}` : head + tail;
}

/** 合并两行的置信度：缺失按另一侧取值；都有时按字符数加权平均 */
export function mergeScore(
  left: null | number | undefined,
  right: null | number | undefined,
  leftLength: number,
  rightLength: number,
) {
  if (left == null) {
    return right ?? null;
  }
  if (right == null) {
    return left;
  }
  const total = leftLength + rightLength;
  if (total <= 0) {
    return (left + right) / 2;
  }
  return (left * leftLength + right * rightLength) / total;
}

/** 默认补录框：宽 = 页宽 80%、左右各留 10%，高 24pt；置于参考行下方，越界时贴底收敛 */
export function defaultSupplementBox(
  reference?: null | ProofreadBox,
  pageWidth = 595,
  pageHeight = 842,
): ProofreadBox {
  const width = pageWidth * 0.8;
  const height = 24;
  const left = (pageWidth - width) / 2;
  const preferredTop = reference
    ? reference.bottom + 8
    : pageHeight - height - 24;
  const top = Math.min(
    Math.max(preferredTop, 0),
    Math.max(pageHeight - height, 0),
  );
  return { bottom: top + height, left, right: left + width, top };
}
