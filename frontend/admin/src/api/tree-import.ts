import type { TreeImportPreviewVo, TreeImportResultVo } from '@mud/contracts';

/**
 * 树形批量导入的前端契约与通道适配。
 * 三结构（部门/文档分类/流程分类）共用同一组类型与交互，差异只在 API 路径与标题。
 * 字段口径见 @mud/contracts 的 TreeImport*（与后端 Api.Contracts 1:1）。
 */
export type {
  TreeImportErrorVo as TreeImportError,
  TreeImportPreviewVo as TreeImportPreview,
  TreeImportResultVo as TreeImportResult,
  TreeNodeDraftVo as TreeNodeDraft,
} from '@mud/contracts';

/** 一个结构的导入通道集合：模板/底稿下载 + 两条解析 + 两条入库 */
export interface TreeImportAdapter {
  /** 下载空白模板（含填写说明） */
  downloadTemplate: () => Promise<unknown>;
  /** 导出当前树为可编辑底稿 */
  downloadTreeTemplate?: () => Promise<unknown>;
  parseExcel: (file: File) => Promise<TreeImportPreviewVo>;
  parseText: (text: string) => Promise<TreeImportPreviewVo>;
  importExcel: (file: File) => Promise<TreeImportResultVo>;
  importText: (text: string) => Promise<TreeImportResultVo>;
}
