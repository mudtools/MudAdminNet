import type CropperType from 'cropperjs';
import type { CropperOptions } from 'cropperjs';

import type { CSSProperties, ImgHTMLAttributes } from 'vue';

export interface CropendResult {
  imgBase64: string;
  imgInfo: { height: number; width: number; x: number; y: number };
}

export interface CropperProps {
  /** 图片 alt 文本 */
  alt?: ImgHTMLAttributes['alt'];
  /** 是否圆形裁剪(circled 时去矩形描边,改由 grid 圆角呈现选区) */
  circled?: boolean;
  /** img crossorigin 属性;跨域读取 canvas 需设 'anonymous' */
  crossorigin?: ImgHTMLAttributes['crossorigin'];
  /** 裁剪区高度(数值或带 px 字符串) */
  height?: number | string;
  /** 作用于 wrapper(即裁剪区)的额外内联样式 */
  imageStyle?: CSSProperties;
  /** 透传给 cropperjs 的 CropperOptions */
  options?: CropperOptions;
  /** 是否实时预览(选区/图片变换时立即输出预览) */
  realTimePreview?: boolean;
  /** 图片源(base64 或 url) */
  src: string;
}

export interface CropperUploadParams {
  file: Blob;
  filename: string;
  name: string;
}

export interface CropperUploadResult {
  url: string;
}

export type Cropper = CropperType;
