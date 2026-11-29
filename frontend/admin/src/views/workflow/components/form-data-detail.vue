<!--
单据详情（只读）：基础信息 + 在线/业务表单 + 附件 + 流程时间线 + 变更记录入口 + A4 打印。
- 表单只读：FormRender 整体 disabled，不渲染提交按钮
- 附件：按办理节点聚合 flow_his_task.ext（oss id 列表）后批量取文件信息
- 变更记录：节点级办理留痕 + 字段级 diff（后端按变量快照对比提供）
- 打印：克隆详情 DOM 到 iframe 并复制页面样式，@page A4 纵向、表格行不跨页
-->
<script setup lang="ts">
import type { FlowExecuteVo } from '@/api/workflow/designer/model';
import type { FlowFormDataDetailVo } from '@/api/workflow/form-data/model';
import type {
  Flow,
  FlowInfoResponse,
  FlowInstanceInfo,
} from '@/api/workflow/instance/model';
import type { DescriptionsProps } from 'antdv-next';

import type { FlowComponentsMapMapKey } from '../register';

import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import { ossInfo } from '@/api/system/oss';
import { executeInstance } from '@/api/workflow/designer';
import { flowFormDataDetail } from '@/api/workflow/form-data';
import { flowInfo, getTaskByBusinessId } from '@/api/workflow/instance';
import { DictTag } from '@/components/dict';
import { getDictOptions } from '@/utils/dict';
import { PrinterOutlined } from '@antdv-next/icons';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { FormRender } from '@mud/workflow/views/start';
import {
  Alert,
  Button,
  Descriptions,
  Divider,
  Drawer,
  Empty,
  Spin,
} from 'antdv-next';

import { flowComponentsMap } from '../register';
import ApprovalTimeline from './approval-timeline.vue';

defineOptions({
  name: 'FormDataDetail',
  inheritAttrs: false,
});

const props = defineProps<{
  /** 业务 id（实例 businessId，单据与流程实例的唯一关联键） */
  businessId?: string;
  /** 单据投影 id（仅 formOnly 模式使用） */
  dataId?: string;
  /** 仅渲染单据投影：不调用实例接口，适用于只有表单数据权限的页面 */
  formOnly?: boolean;
  /** 打印/无数据时的标题回退 */
  title?: string;
}>();

const router = useRouter();

const loading = ref(false);
const error = ref('');
const task = ref<FlowInstanceInfo | null>(null);
const info = ref<FlowInfoResponse>();
const formDetail = ref<FlowFormDataDetailVo>();

const onlineForm = ref<FlowExecuteVo>();
const onlineFormError = ref('');
const onlineFormLoading = ref(false);
let loadRequestSeq = 0;

const statusOptions = getDictOptions(DictEnum.WF_BUSINESS_STATUS);

/** 在线表单数据统一转为对象 */
const onlineData = computed<Record<string, any>>(() => {
  const data = onlineForm.value?.data;
  if (!data) {
    return {};
  }
  if (typeof data === 'string') {
    try {
      return JSON.parse(data);
    } catch {
      return {};
    }
  }
  return data as Record<string, any>;
});

/** 业务表单渲染：按 formPath 精确命中编译期注册表 */
const formComponent = computed(() => {
  if (task.value?.formCustom === 'Y') {
    return undefined;
  }
  const key = task.value?.formPath;
  return key ? flowComponentsMap[key as FlowComponentsMapMapKey] : undefined;
});

const businessRoute = computed(() =>
  (task.value?.formPath ?? '').replace(/^\/+/, ''),
);

function openBusinessPage() {
  if (!businessRoute.value || !props.businessId) {
    return;
  }
  router
    .push({
      path: `/${businessRoute.value}`,
      query: { businessId: props.businessId },
    })
    .catch(() => {
      window.message.warning(`业务页面不存在：/${businessRoute.value}`);
    });
}

interface AttachmentFile {
  name: string;
  ossId: string;
  url: string;
}

interface AttachmentGroup {
  approver: string;
  files: AttachmentFile[];
  nodeName: string;
  time: string;
}

/** 按办理节点聚合附件（同一节点多次办理合并为一条） */
const attachments = ref<AttachmentGroup[]>([]);

async function loadAttachments(list: Flow[], requestSeq: number) {
  const groups = list
    .filter((item) => item.ext)
    .map((item) => ({
      approver: item.approverName || item.approver || '系统',
      nodeName: item.nodeName ?? '',
      ossIds: (item.ext ?? '').split(',').filter(Boolean),
      time: item.updateTime || item.createTime || '',
    }))
    .filter((group) => group.ossIds.length > 0);
  if (groups.length === 0) {
    if (requestSeq === loadRequestSeq) {
      attachments.value = [];
    }
    return;
  }

  try {
    const ids = [...new Set(groups.flatMap((group) => group.ossIds))];
    const files = await ossInfo(ids);
    if (requestSeq !== loadRequestSeq) {
      return;
    }
    const byId = new Map(files.map((file) => [file.ossId, file]));
    attachments.value = groups.map((group) => ({
      approver: group.approver,
      files: group.ossIds
        .map((id) => byId.get(id))
        .filter((file) => file !== undefined)
        .map((file) => ({
          name: file.originalName,
          ossId: file.ossId,
          url: file.url,
        })),
      nodeName: group.nodeName,
      time: group.time,
    }));
  } catch (err) {
    // 无 system:oss:query 权限或文件已被清理时静默降级，不阻断详情
    console.error(err);
    if (requestSeq === loadRequestSeq) {
      attachments.value = [];
    }
  }
}

async function loadFormOnly(current: number) {
  const dataId = props.dataId;
  if (!dataId) {
    loading.value = false;
    error.value = '缺少单据 ID，无法加载详情';
    return;
  }
  loading.value = true;
  error.value = '';
  formDetail.value = undefined;
  try {
    const result = await flowFormDataDetail(dataId);
    if (current === loadRequestSeq) {
      formDetail.value = result;
    }
  } catch (err) {
    if (current === loadRequestSeq) {
      error.value = err instanceof Error ? err.message : '单据详情加载失败';
    }
  } finally {
    if (current === loadRequestSeq) {
      loading.value = false;
    }
  }
}

async function load() {
  const current = ++loadRequestSeq;
  if (props.formOnly) {
    await loadFormOnly(current);
    return;
  }

  const businessId = props.businessId;
  if (!businessId) {
    loading.value = false;
    return;
  }
  loading.value = true;
  error.value = '';
  task.value = null;
  info.value = undefined;
  formDetail.value = undefined;
  onlineForm.value = undefined;
  onlineFormLoading.value = false;
  onlineFormError.value = '';
  attachments.value = [];
  try {
    const [taskResp, flowResp] = await Promise.all([
      getTaskByBusinessId(businessId),
      flowInfo(businessId),
    ]);
    if (current !== loadRequestSeq) {
      return;
    }
    task.value = taskResp ?? null;
    info.value = flowResp;
    if (taskResp?.formCustom === 'Y') {
      onlineFormLoading.value = true;
      try {
        const result = await executeInstance(taskResp.id);
        if (current === loadRequestSeq) {
          onlineForm.value = result;
        }
      } catch (err) {
        if (current === loadRequestSeq) {
          onlineFormError.value =
            err instanceof Error ? err.message : '在线表单加载失败';
        }
      } finally {
        if (current === loadRequestSeq) {
          onlineFormLoading.value = false;
        }
      }
    }
    await loadAttachments(flowResp?.list ?? [], current);
  } catch (err) {
    if (current === loadRequestSeq) {
      error.value = err instanceof Error ? err.message : '单据详情加载失败';
    }
  } finally {
    if (current === loadRequestSeq) {
      loading.value = false;
    }
  }
}

watch([() => props.businessId, () => props.dataId], load);
onMounted(load);
onBeforeUnmount(() => {
  ++loadRequestSeq;
});

/** 变更记录抽屉：节点级办理留痕 + 字段级 diff（对比实例上一条带数据的留痕） */
const recordVisible = ref(false);
const records = computed(() =>
  (info.value?.list ?? []).filter((item) => item.nodeName),
);

/** 变更值展示：null/空串统一显示为「（空）」 */
function formatChangeValue(value?: null | string) {
  return value === null || value === undefined || value === ''
    ? '（空）'
    : value;
}

const detailTitle = computed(
  () =>
    formDetail.value?.businessTitle ||
    task.value?.businessTitle ||
    task.value?.flowName ||
    props.title ||
    '单据详情',
);

const basicItems = computed<DescriptionsProps['items']>(() => [
  { label: '申请人', children: task.value?.createByName || '-' },
  {
    label: '提交时间',
    children: formatDateTime(task.value?.createTime ?? undefined) || '-',
  },
  { label: '流程分类', children: task.value?.categoryName || '-' },
  { label: '业务编号', children: task.value?.businessId || '-' },
]);

const formOnlyItems = computed<DescriptionsProps['items']>(() => {
  const detail = formDetail.value;
  const form = detail?.form;
  return [
    {
      label: '业务单号',
      children: detail?.businessId || props.businessId || '-',
    },
    { label: '业务标题', children: detail?.businessTitle || '-' },
    {
      label: '归属表单',
      children: form?.formName
        ? `${form.formName}（${detail?.formCode ?? '-'} · ${detail?.formVersion ?? '-'}）`
        : (detail?.formCode ?? '-'),
    },
    { label: '申请人', children: detail?.createByName || '-' },
    {
      label: '流程状态',
      children:
        statusOptions.find((item) => item.value === detail?.status)?.label ??
        detail?.status ??
        '-',
    },
    { label: '当前节点', children: detail?.nodeName || '-' },
    {
      label: '提交时间',
      children: formatDateTime(detail?.createTime ?? undefined) || '-',
    },
    { label: '实例编号', children: detail?.instanceId ?? '-' },
  ];
});

const rootRef = ref<HTMLElement>();

const PRINT_STYLE = `
  @page { size: A4 portrait; margin: 12mm; }
  html, body { background: #fff !important; color: #000; }
  body { font-size: 12px; line-height: 1.6; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
  img, svg { max-width: 100% !important; }
  button, .ant-btn, .ant-upload-select { display: none !important; }
  table { width: 100% !important; border-collapse: collapse; }
  table td, table th { border: 1px solid #d9d9d9 !important; padding: 6px 8px; }
  tr, .wf-print-row { break-inside: avoid; }
  .wf-print-section { break-inside: auto; }
  .wf-print-block { break-inside: avoid; }
  .ant-timeline { margin: 0; }
`;

/** 等待克隆文档中的图片、样式与字体就绪，避免打印内容空白或布局抖动 */
async function waitForPrintResources(frameDoc: Document, frameWindow: Window) {
  const pending: Promise<void>[] = [];
  for (const image of Array.from(frameDoc.images)) {
    image.loading = 'eager';
    if (!image.complete) {
      pending.push(
        new Promise<void>((resolve) => {
          image.addEventListener('load', () => resolve(), { once: true });
          image.addEventListener('error', () => resolve(), { once: true });
        }),
      );
    }
  }
  for (const link of Array.from(
    frameDoc.querySelectorAll<HTMLLinkElement>('link[rel="stylesheet"]'),
  )) {
    if (!link.sheet) {
      pending.push(
        new Promise<void>((resolve) => {
          link.addEventListener('load', () => resolve(), { once: true });
          link.addEventListener('error', () => resolve(), { once: true });
        }),
      );
    }
  }
  pending.push(
    frameDoc.fonts?.ready.then(() => undefined) ?? Promise.resolve(),
  );
  await Promise.race([
    Promise.all(pending),
    new Promise<void>((resolve) => frameWindow.setTimeout(resolve, 5000)),
  ]);
}

/** 打印：克隆详情 DOM 到 iframe，复制当前页面样式，保证 A4 下与屏幕一致且不横向溢出 */
async function handlePrint() {
  const root = rootRef.value;
  if (!root) {
    return;
  }
  const iframe = document.createElement('iframe');
  iframe.setAttribute('aria-hidden', 'true');
  iframe.style.cssText =
    'position:fixed;right:0;bottom:0;width:0;height:0;border:0;';
  document.body.appendChild(iframe);
  const frameDoc = iframe.contentDocument;
  const frameWindow = iframe.contentWindow;
  if (!frameDoc || !frameWindow) {
    iframe.remove();
    return;
  }

  frameDoc.open();
  frameDoc.write(
    '<!doctype html><html><head><meta charset="utf-8"></head><body></body></html>',
  );
  frameDoc.close();
  frameDoc.title = detailTitle.value;

  document
    .querySelectorAll('style, link[rel="stylesheet"], link[rel="preload"]')
    .forEach((node) => frameDoc.head.appendChild(node.cloneNode(true)));

  const style = frameDoc.createElement('style');
  style.textContent = PRINT_STYLE;
  frameDoc.head.appendChild(style);

  const content = frameDoc.createElement('div');
  content.className = 'wf-print-root';
  content.innerHTML = root.innerHTML;
  frameDoc.body.appendChild(content);

  const cleanup = () => {
    iframe.remove();
  };
  frameWindow.addEventListener('afterprint', cleanup, { once: true });
  try {
    await waitForPrintResources(frameDoc, frameWindow);
    frameWindow.focus();
    frameWindow.print();
    // 部分浏览器不派发 afterprint（或被拦截），兜底清理（打印对话框可能长时间停留）
    frameWindow.setTimeout(cleanup, 60_000);
  } catch (error) {
    console.error(error);
    cleanup();
  }
}
</script>

<template>
  <div>
    <template v-if="formOnly">
      <div v-if="loading" class="flex justify-center py-12">
        <Spin />
      </div>
      <Alert
        v-else-if="error"
        type="error"
        show-icon
        :message="error"
        class="m-4"
      />
      <div v-else-if="formDetail" class="flex flex-col gap-4 p-4">
        <div class="flex flex-col gap-2">
          <div class="flex items-center gap-2">
            <span class="text-xl font-bold">{{ detailTitle }}</span>
            <DictTag :value="formDetail.status ?? ''" :dicts="statusOptions" />
          </div>
          <span class="text-foreground/60 text-sm">
            {{ formDetail.form?.formName || formDetail.formCode || '在线表单' }}
            <template v-if="formDetail.formVersion">
              （{{ formDetail.formVersion }}）
            </template>
          </span>
        </div>
        <Descriptions
          bordered
          :column="2"
          :items="formOnlyItems"
          size="small"
        />
        <div class="flex flex-col gap-2">
          <div class="text-base font-medium">表单内容</div>
          <div
            v-if="formDetail.form?.formContent"
            class="rounded-md border p-3"
          >
            <FormRender
              disabled
              :content="formDetail.form.formContent"
              :model-value="formDetail.data ?? {}"
            />
          </div>
          <div
            v-else
            class="text-muted-foreground rounded-md border border-dashed px-4 py-6 text-center text-sm"
          >
            该单据没有在线表单内容
          </div>
        </div>
      </div>
      <Empty v-else class="py-12" description="单据不存在或无权查看" />
    </template>
    <template v-else>
      <div v-if="loading" class="flex justify-center py-12">
        <Spin />
      </div>
      <Alert
        v-else-if="error"
        type="error"
        show-icon
        :message="error"
        class="m-4"
      />
      <Empty
        v-else-if="!task"
        class="py-12"
        description="该业务尚未发起流程，暂无单据"
      />
      <div v-else ref="rootRef" class="wf-print-root flex flex-col gap-4 p-4">
        <div class="wf-print-block flex items-start justify-between gap-3">
          <div class="flex flex-col gap-2">
            <div class="flex items-center gap-2">
              <span class="text-xl font-bold">{{ detailTitle }}</span>
              <DictTag :value="task.flowStatus ?? ''" :dicts="statusOptions" />
            </div>
            <span class="text-foreground/60 text-sm">
              {{ task.flowName }}（{{ task.flowCode }} · V{{ task.version }}）
            </span>
          </div>
          <div class="flex shrink-0 items-center gap-2">
            <Button @click="handlePrint">
              <PrinterOutlined />
              打印
            </Button>
            <Button @click="recordVisible = true">变更记录</Button>
          </div>
        </div>

        <Descriptions
          size="small"
          bordered
          :column="2"
          :items="basicItems"
          class="wf-print-block"
        />

        <section class="wf-print-section flex flex-col gap-2">
          <div class="text-base font-medium">表单内容</div>
          <div
            v-if="task.formCustom === 'Y'"
            class="wf-print-block rounded-md border p-3"
          >
            <div v-if="onlineFormLoading" class="flex justify-center py-6">
              <Spin />
            </div>
            <FormRender
              v-else-if="onlineForm?.form?.formContent"
              :key="task.id"
              disabled
              :content="onlineForm.form.formContent"
              :field-permissions="onlineForm.fieldPermissions"
              :model-value="onlineData"
            />
            <div v-else class="text-muted-foreground py-4 text-center text-sm">
              {{ onlineFormError || '该流程节点绑定的在线表单不存在或已失效' }}
            </div>
          </div>
          <component
            :is="formComponent"
            v-else-if="formComponent"
            :business-id="task.businessId ?? ''"
          />
          <div
            v-else
            class="text-muted-foreground rounded-md border border-dashed px-4 py-6 text-center text-sm"
          >
            <div>
              {{
                task.formPath
                  ? `该表单由业务页面承载（路由：/${businessRoute}）`
                  : '该流程未绑定表单'
              }}
            </div>
            <a v-if="businessRoute" @click="openBusinessPage">前往业务页面</a>
          </div>
        </section>

        <section
          v-if="attachments.length > 0"
          class="wf-print-section flex flex-col gap-2"
        >
          <div class="text-base font-medium">附件</div>
          <div
            v-for="group in attachments"
            :key="`${group.nodeName}-${group.time}`"
            class="wf-print-block rounded-md border p-3"
          >
            <div
              class="text-foreground/70 mb-2 flex items-center gap-2 text-sm"
            >
              <span class="font-medium">{{ group.nodeName }}</span>
              <span v-if="group.approver">{{ group.approver }}</span>
              <span>{{ formatDateTime(group.time) }}</span>
            </div>
            <div class="flex flex-wrap gap-x-4 gap-y-2">
              <a
                v-for="file in group.files"
                :key="file.ossId"
                class="text-primary"
                :href="file.url"
                rel="noopener"
                target="_blank"
              >
                <span
                  class="icon-[mingcute--attachment-line] mr-1 size-[16px]"
                ></span>
                {{ file.name }}
              </a>
            </div>
          </div>
        </section>

        <section class="wf-print-section flex flex-col gap-2">
          <div class="text-base font-medium">审批时间线</div>
          <ApprovalTimeline :list="info?.list ?? []" />
        </section>
      </div>
    </template>

    <Drawer
      v-model:open="recordVisible"
      destroy-on-close
      title="变更记录"
      :width="480"
    >
      <Alert
        type="info"
        show-icon
        class="mb-3"
        message="按节点展示办理留痕与字段变更；变更对比同一实例上一条带数据的办理记录。"
      />
      <div v-if="records.length === 0" class="py-8">
        <Empty description="暂无办理记录" />
      </div>
      <div v-else class="flex flex-col gap-3">
        <div
          v-for="record in records"
          :key="`${record.nodeName}-${record.createTime}`"
          class="rounded-md border p-3"
        >
          <div class="mb-1 flex items-center justify-between gap-2">
            <span class="font-medium">{{ record.nodeName }}</span>
            <DictTag
              :value="record.flowStatus ?? ''"
              :dicts="getDictOptions(DictEnum.WF_TASK_STATUS)"
            />
          </div>
          <div class="text-foreground/60 text-sm">
            {{ record.approverName || record.approver || '系统' }}
            <Divider type="vertical" />
            {{
              formatDateTime(
                record.updateTime || record.createTime || undefined,
              )
            }}
          </div>
          <div v-if="record.message" class="mt-2 text-sm break-all">
            {{ record.message }}
          </div>
          <div
            v-if="record.fieldChanges?.length"
            class="mt-2 flex flex-col gap-1 border-t border-dashed pt-2 text-sm"
          >
            <div
              v-for="change in record.fieldChanges"
              :key="change.field"
              class="flex gap-1 break-all"
            >
              <span class="text-foreground/60 shrink-0">
                {{ change.label }}：
              </span>
              <span class="text-foreground/45 line-through">
                {{ formatChangeValue(change.oldValue) }}
              </span>
              <span class="text-foreground/45">→</span>
              <span>{{ formatChangeValue(change.newValue) }}</span>
            </div>
          </div>
        </div>
      </div>
    </Drawer>
  </div>
</template>
