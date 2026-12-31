import type Cropper from 'cropperjs';
import type { CropperSelection } from 'cropperjs';

/** 仅纯数字补 px，`50%` 等带单位的合法尺寸原样透传 */
export function normalizeCssSize(value: number | string) {
  const text = String(value).trim();
  return /^\d+(\.\d+)?$/.test(text) ? `${text}px` : text;
}

/**
 * v2 模板:图片可旋转/缩放/翻转/平移,选区固定 1:1 比例、可移动可缩放。
 * circled 时去掉 outline(矩形描边),改由 grid 的圆角虚线呈现选区边界。
 * --ant-color-primary 会影响背景色,这里必须指定为灰色。
 */
export function buildCropperTemplate(circled: boolean) {
  return `
<cropper-canvas background style="--ant-color-primary: rgba(0,0,0,0.6);border-radius: 6px;">
  <cropper-image rotatable scalable translatable></cropper-image>
  <cropper-shade hidden theme-color="transparent"></cropper-shade>
  <cropper-handle action="select" plain theme-color="transparent"></cropper-handle>
  <cropper-selection aspect-ratio="1" initial-coverage="0.5" movable resizable${
    circled ? '' : ' outlined'
  } theme-color="rgba(255, 255, 255, 0.5)">
    <cropper-grid
      role="grid"
      bordered
      covered
      theme-color="rgba(255, 255, 255, 0.5)"
    ></cropper-grid>
    <cropper-crosshair centered></cropper-crosshair>
    <cropper-handle action="move" theme-color="rgba(255, 255, 255, 0.35)"></cropper-handle>
    <cropper-handle action="n-resize" theme-color="rgba(255, 255, 255, 0.5)"></cropper-handle>
    <cropper-handle action="e-resize" theme-color="rgba(255, 255, 255, 0.5)"></cropper-handle>
    <cropper-handle action="s-resize" theme-color="rgba(255, 255, 255, 0.5)"></cropper-handle>
    <cropper-handle action="w-resize" theme-color="rgba(255, 255, 255, 0.5)"></cropper-handle>
    <cropper-handle action="ne-resize" theme-color="rgba(255, 255, 255, 0.5)"></cropper-handle>
    <cropper-handle action="nw-resize" theme-color="rgba(255, 255, 255, 0.5)"></cropper-handle>
    <cropper-handle action="se-resize" theme-color="rgba(255, 255, 255, 0.5)"></cropper-handle>
    <cropper-handle action="sw-resize" theme-color="rgba(255, 255, 255, 0.5)"></cropper-handle>
  </cropper-selection>
</cropper-canvas>`;
}

// 按原图分辨率计算选区输出 canvas 尺寸,对齐 v1 getCroppedCanvas 的默认行为。
// maxSize 用来限制实时预览的输出尺寸,避免每帧生成大 canvas + png 编码阻塞主线程。
export function getCanvasSizeOptions(
  instance: Cropper,
  selection: CropperSelection,
  maxSize?: number,
): { height?: number; width?: number } {
  const image = instance.getCropperImage();
  const img = image?.$image;
  const selWidth = selection.width;
  if (!image || !img || !selWidth || !img.naturalWidth || !img.naturalHeight) {
    return {};
  }
  const rect = image.getBoundingClientRect();
  if (!rect.width || !rect.height) {
    return {};
  }
  // 等比变换下两者相等;旋转时 image 包围盒会变大、scale 偏小,输出略小但仍清晰
  const scale = Math.min(
    img.naturalWidth / rect.width,
    img.naturalHeight / rect.height,
  );
  const target = Math.round(selWidth * scale);
  const maxSide = Math.min(img.naturalWidth, img.naturalHeight);
  // 选区为 1:1 正方形,输出边长:不低于选区 CSS 尺寸,不高于原图短边
  let size = Math.max(selWidth, Math.min(target, maxSide));
  if (maxSize && size > maxSize) {
    size = maxSize;
  }
  return { width: size, height: size };
}

// Get a circular picture canvas
export async function getRoundedCanvas(
  selection: CropperSelection,
  options: { height?: number; width?: number } = {},
) {
  const sourceCanvas = await selection.$toCanvas(options);
  const canvas = document.createElement('canvas');
  const context = canvas.getContext('2d');
  if (!context) {
    return canvas;
  }
  const width = sourceCanvas.width;
  const height = sourceCanvas.height;
  canvas.width = width;
  canvas.height = height;
  context.imageSmoothingEnabled = true;
  context.drawImage(sourceCanvas, 0, 0, width, height);
  context.globalCompositeOperation = 'destination-in';
  context.beginPath();
  context.arc(
    width / 2,
    height / 2,
    Math.min(width, height) / 2,
    0,
    2 * Math.PI,
    true,
  );
  context.fill();
  return canvas;
}

export interface RenderCropResult {
  dataUrl: string;
  failed: boolean;
}

/**
 * 按选区输出裁剪结果：v2 的 $toCanvas 默认按选区 CSS 尺寸输出，远小于原图分辨率；
 * 这里按原图分辨率重采样并封顶原图短边，maxSize 用于实时预览限速。
 */
export async function renderCroppedDataUrl(
  instance: Cropper,
  selection: CropperSelection,
  options: { circled: boolean; maxSize?: number },
): Promise<RenderCropResult> {
  const canvasOptions = getCanvasSizeOptions(
    instance,
    selection,
    options.maxSize,
  );
  let canvas: HTMLCanvasElement;
  try {
    canvas = options.circled
      ? await getRoundedCanvas(selection, canvasOptions)
      : await selection.$toCanvas(canvasOptions);
  } catch {
    return { dataUrl: '', failed: true };
  }
  return new Promise<RenderCropResult>((resolve) => {
    canvas.toBlob((blob) => {
      if (!blob) {
        resolve({ dataUrl: '', failed: false });
        return;
      }
      const fileReader: FileReader = new FileReader();
      fileReader.onloadend = (e) => {
        resolve({
          dataUrl: (e.target?.result as string) ?? '',
          failed: false,
        });
      };
      fileReader.onerror = () => {
        resolve({ dataUrl: '', failed: true });
      };
      fileReader.readAsDataURL(blob);
    }, 'image/png');
  });
}
