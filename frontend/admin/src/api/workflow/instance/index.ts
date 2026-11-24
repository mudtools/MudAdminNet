import type { ID, IDS, PageQuery, PageResult } from '@/api/common';

import type { TaskInfo } from '../task/model';
import type {
  FlowFormOption,
  FlowInfoResponse,
  FlowInstanceVariableResp,
  FlowMigrateInfo,
  FlowMigrateReqData,
} from './model';

import { commonExport } from '@/api/helper';
import { alovaInstance } from '@/utils/http';

/**
 * @param businessId 业务ID
 * @returns TaskInfo
 */
export function getTaskByBusinessId(businessId: string) {
  return alovaInstance.get<TaskInfo>(
    `/workflow/instance/getInfo/${businessId}`,
  );
}

/**
 * 分页查询正在运行的流程实例
 * @param params
 * @returns
 */
export function pageByRunning(params?: PageQuery) {
  return alovaInstance.get('/workflow/instance/pageByRunning', { params });
}

/**
 * pageByFinish
 * @param params
 * @returns
 */
export function pageByFinish(params?: PageQuery) {
  return alovaInstance.get('/workflow/instance/pageByFinish', { params });
}

/**
 * 按照业务id删除流程实例
 * @param businessIds 业务id
 */
export function deleteByBusinessIds(businessIds: IDS) {
  return alovaInstance.deleteWithMsg<void>(
    `/workflow/instance/deleteByBusinessIds/${businessIds}`,
  );
}

/**
 * 实例列表表单筛选选项（定义级在线表单去重，值与 formPath 查询参数同域）
 */
export function instanceFormOptions() {
  return alovaInstance.get<FlowFormOption[]>('/workflow/instance/formOptions');
}

/**
 * 导出流程实例（筛选条件走 query；type 与页面运行中/已完成切换一致）
 * @param params 与列表查询同形状
 */
export function instanceExport(params?: Record<string, any>) {
  return commonExport('/workflow/instance/export', params ?? {});
}

/**
 * 按照实例id删除流程实例
 * @param instanceIds 实例id
 */
export function deleteByInstanceIds(instanceIds: IDS) {
  return alovaInstance.deleteWithMsg<void>(
    `/workflow/instance/deleteByInstanceIds/${instanceIds}`,
  );
}

/**
 * 撤销流程
 * @param data
 */
export function cancelProcessApply(data: { businessId: ID; message?: string }) {
  return alovaInstance.putWithMsg<void>(
    '/workflow/instance/cancelProcessApply',
    data,
  );
}

/**
 * 激活/挂起流程实例
 * @param instanceId
 * @param active
 */
export function workflowInstanceActive(instanceId: ID, active: boolean) {
  return alovaInstance.putWithMsg<void>(
    `/workflow/instance/active/${instanceId}?active=${active}`,
  );
}

/**
 * 获取当前登录人发起的流程实例
 * @param params
 * @returns PageResult<Flow>
 */
export function pageByCurrent(params?: PageQuery) {
  return alovaInstance.get<PageResult<TaskInfo>>(
    '/workflow/instance/pageByCurrent',
    { params },
  );
}

/**
 * 获取流程图，流程记录
 * @param businessId 业务标识
 * @returns 流程图，流程记录
 */
export function flowInfo(businessId: string) {
  return alovaInstance.get<FlowInfoResponse>(
    `/workflow/instance/flowHisTaskList/${businessId}`,
    {
      // .NET 端历史字段为 approverName/flowTaskStatus，映射到时间线消费的 approveName/flowStatus
      transform: (data) => {
        const info = data as FlowInfoResponse;
        info.list = (info.list ?? []).map((item) => ({
          ...item,
          approveName: item.approveName ?? item.approverName ?? '',
          flowStatus: item.flowStatus ?? item.flowTaskStatus,
          updateTime: item.updateTime ?? item.createTime,
        }));
        return info;
      },
    },
  );
}

/**
 * 获取流程变量
 * @param instanceId
 * @returns Map<string,any>
 */
export function instanceVariable(instanceId: string) {
  return alovaInstance.get<FlowInstanceVariableResp>(
    `/workflow/instance/instanceVariable/${instanceId}`,
  );
}

/**
 * 获取复活流程的目标节点（已结束实例所属定义内的审批节点）
 * @param instanceId 实例ID
 */
export function getReviveNode(instanceId: ID) {
  return alovaInstance.get<{ nodeCode: string; nodeName: string }[]>(
    `/workflow/instance/getReviveNode/${instanceId}`,
  );
}

/**
 * 复活已结束流程实例：按指定审批节点重建待办
 * @param data instanceId 实例ID；nodeCode 目标节点（缺省按实例当前节点或首个审批节点）；message 复活原因
 */
export function reviveInstance(data: {
  instanceId: ID;
  message?: string;
  nodeCode?: string;
}) {
  return alovaInstance.postWithMsg<boolean>('/workflow/instance/revive', data);
}

/**
 * 获取实例版本迁移选项（当前待办节点 + 同编码已发布版本）
 * @param instanceId 实例ID
 */
export function getMigrateInfo(instanceId: ID) {
  return alovaInstance.get<FlowMigrateInfo>(
    `/workflow/instance/getMigrateInfo/${instanceId}`,
  );
}

/**
 * 迁移在途实例到同一流程编码的另一个已发布版本
 * @param data 实例ID、目标版本、节点映射与迁移说明
 */
export function migrateInstance(data: FlowMigrateReqData) {
  return alovaInstance.postWithMsg<boolean>('/workflow/instance/migrate', data);
}

/**
 * 作废流程
 */
export function workflowInstanceInvalid(data: {
  comment?: string;
  id: string;
}) {
  return alovaInstance.postWithMsg<void>('/workflow/instance/invalid', data);
}

/**
 * 修改流程参数
 * @param data 参数
 * @param data.instanceId 实例ID
 * @param data.key 参数key
 * @param data.value 值
 * @returns void
 */
export function updateFlowVariable(data: {
  instanceId: string;
  key: string;
  value: any;
}) {
  return alovaInstance.putWithMsg<void>(
    '/workflow/instance/updateVariable',
    data,
  );
}
