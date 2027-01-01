import type { ComponentRecordType } from '@/types';

export const componentViews: ComponentRecordType = {
  'ai/run-records/index.vue': () => import('@/views/ai/run-records/index.vue'),
  'ai/auto-task/index.vue': () => import('@/views/ai/auto-task/index.vue'),
  'ai/agent/edit.vue': () => import('@/views/ai/agent/edit.vue'),
  'ai/agent/index.vue': () => import('@/views/ai/agent/index.vue'),
  'ai/eval/index.vue': () => import('@/views/ai/eval/index.vue'),
  'ai/assistant/index.vue': () => import('@/views/ai/assistant/index.vue'),
  'ai/mcp-server/index.vue': () => import('@/views/ai/mcp-server/index.vue'),
  'ai/memory/index.vue': () => import('@/views/ai/memory/index.vue'),
  'ai/model/index.vue': () => import('@/views/ai/model/index.vue'),
  'ai/prompt/index.vue': () => import('@/views/ai/prompt/index.vue'),
  'ai/quota/index.vue': () => import('@/views/ai/quota/index.vue'),
  'ai/skill/index.vue': () => import('@/views/ai/skill/index.vue'),
  'ai/tool/index.vue': () => import('@/views/ai/tool/index.vue'),
  'ai/usage/index.vue': () => import('@/views/ai/usage/index.vue'),
  'document/access-log/index.vue': () =>
    import('@/views/document/access-log/index.vue'),
  'document/category/index.vue': () =>
    import('@/views/document/category/index.vue'),
  'document/list/index.vue': () => import('@/views/document/list/index.vue'),
  'document/permission/index.vue': () =>
    import('@/views/document/permission/index.vue'),
  'document/recycle/index.vue': () =>
    import('@/views/document/recycle/index.vue'),
  'document/report/index.vue': () =>
    import('@/views/document/report/index.vue'),
  'document/share/index.vue': () => import('@/views/document/share/index.vue'),
  'document/tag/index.vue': () => import('@/views/document/tag/index.vue'),
  'monitor/cache/index.vue': () => import('@/views/monitor/cache/index.vue'),
  'monitor/logininfo/index.vue': () =>
    import('@/views/monitor/logininfo/index.vue'),
  'monitor/online/index.vue': () => import('@/views/monitor/online/index.vue'),
  'monitor/operlog/index.vue': () =>
    import('@/views/monitor/operlog/index.vue'),
  'monitor/scheduler/overview/index.vue': () =>
    import('@/views/monitor/scheduler/overview/index.vue'),
  'monitor/scheduler/jobs/index.vue': () =>
    import('@/views/monitor/scheduler/jobs/index.vue'),
  'monitor/scheduler/logs/index.vue': () =>
    import('@/views/monitor/scheduler/logs/index.vue'),
  'monitor/scheduler/instances/index.vue': () =>
    import('@/views/monitor/scheduler/instances/index.vue'),
  'monitor/server/index.vue': () => import('@/views/monitor/server/index.vue'),
  'system/bill-rule/index.vue': () =>
    import('@/views/system/bill-rule/index.vue'),
  'system/business-app/index.vue': () =>
    import('@/views/system/business-app/index.vue'),
  'ai-knowledge/documents/index.vue': () =>
    import('@/views/ai-knowledge/documents/index.vue'),
  'ai-knowledge/library/index.vue': () =>
    import('@/views/ai-knowledge/library/index.vue'),
  'ai-knowledge/retrieval/index.vue': () =>
    import('@/views/ai-knowledge/retrieval/index.vue'),
  'system/client/index.vue': () => import('@/views/system/client/index.vue'),
  'system/config/index.vue': () => import('@/views/system/config/index.vue'),
  'system/dept/index.vue': () => import('@/views/system/dept/index.vue'),
  'system/dict/data.vue': () => import('@/views/system/dict/data.vue'),
  'system/dict/index.vue': () => import('@/views/system/dict/index.vue'),
  'system/dict/type/index.vue': () =>
    import('@/views/system/dict/type/index.vue'),
  'system/menu/index.vue': () => import('@/views/system/menu/index.vue'),
  'system/module-seed/index.vue': () =>
    import('@/views/system/module-seed/index.vue'),
  'system/notice/index.vue': () => import('@/views/system/notice/index.vue'),
  'system/oss-config/index.vue': () =>
    import('@/views/system/oss-config/index.vue'),
  'system/oss/index.vue': () => import('@/views/system/oss/index.vue'),
  'system/post/index.vue': () => import('@/views/system/post/index.vue'),
  'system/role/authUser.vue': () => import('@/views/system/role/authUser.vue'),
  'system/role/index.vue': () => import('@/views/system/role/index.vue'),
  'system/sensitive-term/index.vue': () =>
    import('@/views/system/sensitive-term/index.vue'),
  'system/user/authRole.vue': () => import('@/views/system/user/authRole.vue'),
  'system/user/index.vue': () => import('@/views/system/user/index.vue'),
  'tool/gen/editTable.vue': () => import('@/views/tool/gen/editTable.vue'),
  'tool/gen/index.vue': () => import('@/views/tool/gen/index.vue'),
  'workflow/category/index.vue': () =>
    import('@/views/workflow/category/index.vue'),
  'workflow/connector/index.vue': () =>
    import('@/views/workflow/connector/index.vue'),
  'workflow/delegate/index.vue': () =>
    import('@/views/workflow/delegate/index.vue'),
  'workflow/eventWait/index.vue': () =>
    import('@/views/workflow/eventWait/index.vue'),
  'workflow/form/data.vue': () => import('@/views/workflow/form/data.vue'),
  'workflow/form/design.vue': () => import('@/views/workflow/form/design.vue'),
  'workflow/form/detail.vue': () => import('@/views/workflow/form/detail.vue'),
  'workflow/form/index.vue': () => import('@/views/workflow/form/index.vue'),
  'workflow/monitor/index.vue': () =>
    import('@/views/workflow/monitor/index.vue'),
  'workflow/print/index.vue': () => import('@/views/workflow/print/index.vue'),
  'workflow/processDefinition/design.vue': () =>
    import('@/views/workflow/processDefinition/design.vue'),
  'workflow/processDefinition/index.vue': () =>
    import('@/views/workflow/processDefinition/index.vue'),
  'workflow/processInstance/index.vue': () =>
    import('@/views/workflow/processInstance/index.vue'),
  'workflow/spel/index.vue': () => import('@/views/workflow/spel/index.vue'),
  'workflow/task/allTaskWaiting.vue': () =>
    import('@/views/workflow/task/allTaskWaiting.vue'),
  'workflow/trigger/index.vue': () =>
    import('@/views/workflow/trigger/index.vue'),
};
