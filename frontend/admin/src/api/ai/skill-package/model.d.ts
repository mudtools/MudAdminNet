/** 技能包状态：0 启用 / 1 停用（与后端 SysAiSkillPackage 一致） */
export type AiSkillPackageStatus = '0' | '1';

/** AI 技能包读模型（后端 AiSkillPackageVo）；Content 仅详情接口返回 */
export interface AiSkillPackage {
  id: string;
  name: string;
  /** 当前版本号；发布快照按引用版本读取 */
  version: number;
  description: string;
  status: AiSkillPackageStatus;
  /** 资源清单路径（摘要不返回，避免列表页放大报文） */
  resources: string[];
  createTime?: string;
  updateTime?: string;
}

/** 技能包列表筛选 */
export interface AiSkillPackageListQuery {
  beginTime?: string;
  endTime?: string;
  name?: string;
  status?: '-1' | AiSkillPackageStatus;
}

/** 技能包上传结果（后端 AiSkillUploadResult） */
export interface AiSkillUploadResult {
  id: string;
  name: string;
  message: string;
}

/** 批量启停入参 */
export interface AiSkillPackageStatusPayload {
  ids: string[];
  status: AiSkillPackageStatus;
}
