import type { ID, IDS } from '@/api/common';
import type { TreeImportPreview, TreeImportResult } from '@/api/tree-import';

import type {
  CategoryForm,
  CategoryQuery,
  CategoryTree,
  CategoryVO,
} from './model';

import { commonExport, ContentTypeEnum } from '@/api/helper';
import { runtime } from '@/runtime';

/** 树导入 multipart 字段名与后端 IFormFile file 对齐 */
function toImportForm(file: File) {
  const data = new FormData();
  data.append('file', file);
  return {
    data,
    options: { headers: { 'Content-Type': ContentTypeEnum.FORM_DATA } },
  };
}

/**
 * 获取流程分类树列表
 * @returns tree
 */
export function categoryTree() {
  return runtime.http.get<CategoryTree[]>('/workflow/category/categoryTree');
}

/**
 * 查询流程分类列表
 * @param params
 * @returns 流程分类列表
 */
export function categoryList(params?: CategoryQuery) {
  return runtime.http.get<CategoryVO[]>(`/workflow/category/list`, { params });
}

/**
 * 导出流程分类（筛选条件走 query，与列表同形状）
 * @param data 查询参数
 * @returns blob
 */
export function categoryExport(data: Record<string, any>) {
  return commonExport('/workflow/category/export', data);
}

/**
 * 查询流程分类详情
 * @param id id
 * @returns 流程分类详情
 */
export function categoryInfo(id: ID) {
  return runtime.http.get<CategoryVO>(`/workflow/category/${id}`);
}

/** 下载流程分类树导入模板（含填写说明） */
export function categoryImportTemplate() {
  return runtime.http.get<Blob>('/workflow/category/import/template', {
    isReturnNativeResponse: true,
    isTransformResponse: false,
    responseType: 'blob',
    timeout: 60_000,
  });
}

/** 导出当前流程分类树为可编辑底稿 */
export function categoryImportTreeTemplate() {
  return runtime.http.get<Blob>('/workflow/category/import/tree-template', {
    isReturnNativeResponse: true,
    isTransformResponse: false,
    responseType: 'blob',
    timeout: 60_000,
  });
}

/** 解析流程分类导入文件，只预览不落库 */
export function categoryImportParse(file: File) {
  const { data, options } = toImportForm(file);
  return runtime.http.post<TreeImportPreview>(
    '/workflow/category/import/parse',
    data,
    options,
  );
}

/** 解析文本粘贴的流程分类路径 */
export function categoryImportParseText(text: string) {
  return runtime.http.post<TreeImportPreview>(
    '/workflow/category/import/parse-text',
    { text },
  );
}

/** 确认导入流程分类树：整批事务 */
export function categoryImportExcel(file: File) {
  const { data, options } = toImportForm(file);
  return runtime.http.post<TreeImportResult>(
    '/workflow/category/import',
    data,
    options,
  );
}

/** 确认导入文本粘贴的流程分类路径 */
export function categoryImportText(text: string) {
  return runtime.http.post<TreeImportResult>('/workflow/category/import/text', {
    text,
  });
}

/**
 * 新增流程分类
 * @param data
 * @returns void
 */
export function categoryAdd(data: CategoryForm) {
  return runtime.http.postWithMsg<void>('/workflow/category', data);
}

/**
 * 更新流程分类
 * @param data
 * @returns void
 */
export function categoryUpdate(data: CategoryForm) {
  return runtime.http.putWithMsg<void>('/workflow/category', data);
}

/**
 * 删除流程分类
 * @param id id
 * @returns void
 */
export function categoryRemove(id: ID | IDS) {
  return runtime.http.deleteWithMsg<void>(`/workflow/category/${id}`);
}
