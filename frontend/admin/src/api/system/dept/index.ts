import type { ID } from '@/api/common';
import type { TreeImportPreview, TreeImportResult } from '@/api/tree-import';

import type { Dept } from './model';

import { ContentTypeEnum } from '@/api/helper';
import { runtime } from '@/runtime';

enum Api {
  deptList = '/system/dept/list',
  deptNodeInfo = '/system/dept/list/exclude',
  importParse = '/system/dept/import/parse',
  importParseText = '/system/dept/import/parse-text',
  importTemplate = '/system/dept/import/template',
  importText = '/system/dept/import/text',
  importTreeTemplate = '/system/dept/import/tree-template',
  root = '/system/dept',
}

/** 树导入 multipart 字段名与后端 IFormFile file 对齐 */
function importFormOptions() {
  return { headers: { 'Content-Type': ContentTypeEnum.FORM_DATA } };
}

function toImportForm(file: File) {
  const data = new FormData();
  data.append('file', file);
  return data;
}

/** 下载部门树导入模板（含填写说明） */
export function deptImportTemplate() {
  return runtime.http.get<Blob>(Api.importTemplate, {
    isReturnNativeResponse: true,
    isTransformResponse: false,
    responseType: 'blob',
    timeout: 60_000,
  });
}

/** 导出当前部门树为可编辑底稿（改完直接回传即可） */
export function deptImportTreeTemplate() {
  return runtime.http.get<Blob>(Api.importTreeTemplate, {
    isReturnNativeResponse: true,
    isTransformResponse: false,
    responseType: 'blob',
    timeout: 60_000,
  });
}

/** 解析部门导入文件，只预览不落库 */
export function deptImportParse(file: File) {
  return runtime.http.post<TreeImportPreview>(
    Api.importParse,
    toImportForm(file),
    importFormOptions(),
  );
}

/** 解析文本粘贴的部门路径 */
export function deptImportParseText(text: string) {
  return runtime.http.post<TreeImportPreview>(Api.importParseText, { text });
}

/** 确认导入部门树：整批事务，任一行不合法则全部回滚 */
export function deptImportExcel(file: File) {
  return runtime.http.post<TreeImportResult>(
    '/system/dept/import',
    toImportForm(file),
    importFormOptions(),
  );
}

/** 确认导入文本粘贴的部门路径 */
export function deptImportText(text: string) {
  return runtime.http.post<TreeImportResult>(Api.importText, { text });
}

/**
 * 部门列表
 * @returns list
 */
export function deptList(params?: { deptName?: string; status?: string }) {
  return runtime.http.get<Dept[]>(Api.deptList, { params });
}

/**
 * 查询部门列表（排除节点）
 * @param deptId 部门ID
 * @returns void
 */
export function deptNodeList(deptId: ID) {
  return runtime.http.get<Dept[]>(`${Api.deptNodeInfo}/${deptId}`);
}

/**
 * 部门详情
 * @param deptId 部门id
 * @returns 部门信息
 */
export function deptInfo(deptId: ID) {
  return runtime.http.get<Dept>(`${Api.root}/${deptId}`);
}

/**
 * 部门新增
 * @param data 参数
 */
export function deptAdd(data: Partial<Dept>) {
  return runtime.http.postWithMsg<void>(Api.root, data);
}

/**
 * 部门更新
 * @param data 参数
 */
export function deptUpdate(data: Partial<Dept>) {
  return runtime.http.putWithMsg<void>(Api.root, data);
}

/**
 * 注意这里只允许单删除
 * @param deptId ID
 * @returns void
 */
export function deptRemove(deptId: ID) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${deptId}`);
}
