import type { BaseUploadProps, CustomGetter, UploadType } from './props';

import { isFunction } from 'lodash-es';

/**
 * 自定义文件显示名称 需要区分不同的接口
 */
export function resolveFilename(
  props: Readonly<BaseUploadProps>,
  cb: Parameters<CustomGetter<string>>[0],
) {
  if (isFunction(props.customFilename)) {
    return props.customFilename(cb);
  }
  // info接口
  if (cb.type === 'info') {
    return cb.response.originalName;
  }
  // 上传接口
  return cb.response.fileName;
}

/**
 * 自定义缩略图 需要区分不同的接口
 */
export function resolveThumbUrl(
  props: Readonly<BaseUploadProps>,
  uploadType: UploadType,
  cb: Parameters<CustomGetter<undefined>>[0],
) {
  if (isFunction(props.customThumbUrl)) {
    return props.customThumbUrl(cb);
  }
  // image 默认返回图片链接（info 与上传接口返回结构一致）
  if (uploadType === 'image') {
    return cb.response.url;
  }
  // 文件默认返回空 走antd默认的预览图逻辑
  return undefined;
}
