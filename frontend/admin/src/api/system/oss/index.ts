import type { ID, IDS, PageQuery, PageResult } from '@/api/common';

import type { OssFile } from './model';

import { ContentTypeEnum } from '@/api/helper';
import { runtime } from '@/runtime';

enum Api {
  ossDownload = '/resource/oss/download',
  ossInfo = '/resource/oss/listByIds',
  ossList = '/resource/oss/list',
  ossPresignedUrl = '/resource/oss/presignedUrl',
  ossUpload = '/resource/oss/upload',
  root = '/resource/oss',
}

/**
 * 文件list
 * @param params 参数
 * @returns 分页
 */
export function ossList(params?: PageQuery) {
  return runtime.http.get<PageResult<OssFile>>(Api.ossList, { params });
}

/**
 * 查询文件信息 返回为数组
 * @param ossIds id数组
 * @returns 信息数组
 */
export function ossInfo(ossIds: ID | IDS) {
  return runtime.http.get<OssFile[]>(`${Api.ossInfo}/${ossIds}`);
}

/**
 * @deprecated 使用apps/web-antd/src/api/core/upload.ts uploadApi方法
 * @param file 文件
 * @returns void
 */
export function ossUpload(file: Blob | File) {
  const formData = new FormData();
  formData.append('file', file);
  return runtime.http.postWithMsg(Api.ossUpload, formData, {
    headers: { 'Content-Type': ContentTypeEnum.FORM_DATA },
    timeout: 30 * 1000,
  });
}

/**
 * 下载文件  返回为二进制
 * @param ossId ossId
 * @returns blob
 */
export function ossDownload(ossId: ID) {
  return runtime.http.get<Blob>(`${Api.ossDownload}/${ossId}`, {
    responseType: 'blob',
    timeout: 30 * 1000,
    isTransformResponse: false,
  });
}

/**
 * 获取预签名下载地址（短时直链，不含用户令牌；过期默认 1 小时，上限 7 天）
 * 本地磁盘 provider 会退化为 /upload 静态直链；权限不足或直链不可用时由调用方回退 blob 下载。
 * @param ossId ossId
 * @param expireSeconds 过期秒数（可选）
 * @returns 预签名 URL
 */
export function ossPresignedUrl(ossId: ID, expireSeconds?: number) {
  return runtime.http.get<string>(`${Api.ossPresignedUrl}/${ossId}`, {
    params: expireSeconds ? { expireSeconds } : undefined,
  });
}

/**
 * 删除文件
 * @param ossIds id数组
 * @returns void
 */
export function ossRemove(ossIds: IDS) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${ossIds}`);
}
