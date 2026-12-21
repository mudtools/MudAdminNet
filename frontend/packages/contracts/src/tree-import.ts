/**
 * 树形批量导入的前端契约：与后端 MudAdmin.Api.Contracts.TreeImport 1:1（camelCase）。
 * 部门 / 文档分类 / 流程分类三结构共用，差异只在接口路径。
 */

/** 预览树节点（名称路径 + 层级 + 排序 + 节点类型） */
export interface TreeNodeDraftVo {
  /** 来源行号 */
  rowNumber: number;
  /** 节点完整路径 */
  path: string;
  /** 节点名称（路径末段） */
  name: string;
  /** 层级（根级为 1） */
  depth: number;
  /** 同级排序值 */
  order: number;
  /** 是否为自动补齐的中间层 */
  isSupplement: boolean;
  /** 实际生效编码（仅文档目录，含自动生成结果） */
  code?: string;
}

/** 逐行错误（行号 + 错误码 + 中文原因） */
export interface TreeImportErrorVo {
  /** 来源行号 */
  rowNumber: number;
  /** 错误码（见后端 TreeImportErrorCodes） */
  code: string;
  /** 中文原因 */
  message: string;
}

/** 预览响应：可导入节点 + 逐行错误 */
export interface TreeImportPreviewVo {
  /** 参与解析的数据行总数 */
  totalRows: number;
  /** 解析通过、待创建的节点数（含自动补齐中间层） */
  validRows: number;
  /** 错误行数 */
  errorCount: number;
  /** 待创建节点（供前端渲染预览树） */
  nodes: TreeNodeDraftVo[];
  /** 逐行错误 */
  errors: TreeImportErrorVo[];
}

/** 确认导入结果：成功或携带错误清单（有错误时零落库） */
export interface TreeImportResultVo {
  /** 提交行数 */
  totalRows: number;
  /** 成功创建行数（含自动补齐中间层） */
  successRows: number;
  /** 错误行数 */
  errorCount: number;
  /** 是否全部成功 */
  success: boolean;
  /** 逐行错误（入库二次校验产生） */
  errors: TreeImportErrorVo[];
}
