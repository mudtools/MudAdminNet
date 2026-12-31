import type {
  AiAutoTask,
  AiAutoTaskBo,
  AiAutoTaskOptions,
  AiAutoTaskRecipientOption,
  AiAutoTaskSchedule,
  AiAutoTaskSchedulePreview,
} from '@mud/contracts/ai';

import { runtime } from '@/runtime';

enum Api {
  list = '/ai/auto-task/list',
  options = '/ai/auto-task/options',
  preview = '/ai/auto-task/preview',
  recipients = '/ai/auto-task/recipients',
  root = '/ai/auto-task',
}

/** 当前用户可见的自动任务定义列表（权限码 ai:auto-task:list） */
export function aiAutoTaskList() {
  return runtime.http.get<AiAutoTask[]>(Api.list);
}

/** 表单与筛选元数据：总开关 / 默认值 / 智能体 / 可写工具（权限码 ai:auto-task:list） */
export function aiAutoTaskOptions() {
  return runtime.http.get<AiAutoTaskOptions>(Api.options);
}

/** 执行计划换算与未来触发预览（权限码 ai:auto-task:list） */
export function aiAutoTaskPreview(schedule: AiAutoTaskSchedule) {
  return runtime.http.post<AiAutoTaskSchedulePreview>(Api.preview, schedule);
}

/** 接收人检索：仅启用用户，最多 20 条（权限码 ai:auto-task:manage） */
export function aiAutoTaskRecipients(keyword?: string) {
  return runtime.http.get<AiAutoTaskRecipientOption[]>(Api.recipients, {
    params: keyword ? { keyword } : undefined,
  });
}

/** 新建自动任务（权限码 ai:auto-task:manage） */
export function aiAutoTaskCreate(data: AiAutoTaskBo) {
  return runtime.http.post<string>(Api.root, data);
}

/** 编辑自动任务（权限码 ai:auto-task:manage） */
export function aiAutoTaskUpdate(jobId: string, data: AiAutoTaskBo) {
  return runtime.http.put<boolean>(`${Api.root}/${jobId}`, data);
}

/** 暂停自动任务（权限码 ai:auto-task:manage） */
export function aiAutoTaskPause(jobId: string) {
  return runtime.http.postWithMsg<boolean>(`${Api.root}/${jobId}/pause`);
}

/** 恢复自动任务（权限码 ai:auto-task:manage） */
export function aiAutoTaskResume(jobId: string) {
  return runtime.http.postWithMsg<boolean>(`${Api.root}/${jobId}/resume`);
}

/** 立即运行自动任务一次（权限码 ai:auto-task:manage） */
export function aiAutoTaskTrigger(jobId: string) {
  return runtime.http.postWithMsg<boolean>(`${Api.root}/${jobId}/trigger`);
}

/** 删除自动任务定义（不影响历史运行记录；权限码 ai:auto-task:manage） */
export function aiAutoTaskRemove(jobId: string) {
  return runtime.http.deleteWithMsg<boolean>(`${Api.root}/${jobId}`);
}
