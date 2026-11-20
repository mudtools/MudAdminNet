<script setup lang="ts">
import type {
  ChildNodeVo,
  HandlerAuthVo,
  ListenerVo,
  TreeVo,
} from '@/api/workflow/designer/model';
import type { FormInstance, Rule } from 'antdv-next';

import { computed, nextTick, onMounted, ref, watch } from 'vue';

import {
  handlerFeedback,
  listenerList,
  nodeExt,
} from '@/api/workflow/designer';
import { useVbenModal } from '@/components';
import { QuestionCircleOutlined } from '@antdv-next/icons';
import {
  Button,
  Form,
  FormItem,
  Input,
  Modal,
  Radio,
  RadioGroup,
  Select,
  TabPane,
  Tabs,
  TextArea,
  Tooltip,
} from 'antdv-next';

import HandlerSelectModal from '../../handler/handler-select-modal.vue';
import ListenerRows from '../../property/listener-rows.vue';
import NodeExtList from '../../property/node-ext-list.vue';
import {
  buildNodeRatio,
  initExtDefaults,
  isExpressionType,
  nodeRatioPlaceholder,
  validateExpression,
  validatePassCount,
  validatePassRatio,
} from '../../property/property-format';
import { getPreviousNodes } from '../core/tool';

defineOptions({ name: 'BetweenPanel' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    /** 自定义表单路径树（query-def 下发） */
    formPathList?: TreeVo[];
    /** 节点表单（与容器共享引用） */
    modelValue?: Record<string, any>;
    /** 画布节点列表（LogicFlow getGraphData().nodes） */
    nodes?: any[];
    /** 画布边列表（LogicFlow getGraphData().edges） */
    skips?: any[];
  }>(),
  {
    disabled: false,
    formPathList: () => [],
    modelValue: () => ({}),
    nodes: () => [],
    skips: () => [],
  },
);

const formRef = ref<FormInstance>();
const form = props.modelValue;
form.ext ??= {};

/**
 * 节点事件只读提示（W-04 / ADR-12）：设计器不提供事件编辑 UI，
 * 但保存时必须原样带回，否则已配置的定时/消息/边界事件会被静默丢弃。
 */
const nodeEventLabel = computed(() => {
  const event = form.event as
    | undefined
    | { attachedTo?: string; interrupting?: string; name?: string; type?: string };
  if (!event?.type) {
    return '';
  }
  const parts = [event.type];
  if (event.name) {
    parts.push(`事件名 ${event.name}`);
  }
  if (event.attachedTo) {
    parts.push(`挂载于 ${event.attachedTo}`);
  }
  parts.push(event.interrupting === 'Y' ? '中断' : '非中断');
  return parts.join('，');
});
const tabsValue = ref('1');
const baseExtCollapsed = ref(false);

/** node-ext 基础设置页签扩展项（type=1） */
const baseList = ref<ChildNodeVo[]>([]);
/** node-ext 动态页签（type=2） */
const extTabs = ref<{ code: string; name: string }[]>([]);
const buttonList = ref<Record<string, ChildNodeVo[]>>({});
const listeners = ref<ListenerVo[]>([]);
const permissionRows = ref<HandlerAuthVo[]>([]);

const nodeBaseRef = ref<InstanceType<typeof NodeExtList>>();
const extRefs = ref<Record<string, InstanceType<typeof NodeExtList>>>({});

const [SelectModal, selectModalApi] = useVbenModal({
  connectedComponent: HandlerSelectModal,
});

const ratioTypeOptions = [
  { label: '通过率', value: 'passRatio' },
  { label: '固定通过人数', value: 'passCount' },
  { label: '固定驳回人数', value: 'rejectCount' },
  { label: '默认表达式', value: 'default' },
  { label: 'spel表达式', value: 'spel' },
];

const wayOptions = [
  { value: '1', label: '或签', tip: '只需一个人审批' },
  {
    value: '2',
    label: '票签',
    tip: '部分办理人审批，建议选择用户；如果选择角色或者部门等，需自行通过办理人表达式或者监听器，转成具体办理用户',
  },
  {
    value: '3',
    label: '会签',
    tip: '所有办理都需要审批，建议选择用户；如果选择角色或者部门等，需自行通过办理人表达式或者监听器，转成具体办理用户',
  },
];

/** 驳回到指定节点候选：当前节点的全部前置节点（排除开始/网关） */
const filteredNodes = computed(() => {
  const previous = getPreviousNodes(props.nodes, props.skips, form.nodeCode);
  return previous.filter(
    (node: any) =>
      !['inclusive', 'parallel', 'serial', 'start'].includes(node.type),
  );
});

const ratioRules = computed<Rule[]>(() => {
  const type = form.nodeRatioType;
  if (!type) return [];
  const validator =
    type === 'passRatio'
      ? validatePassRatio
      : ['passCount', 'rejectCount'].includes(type)
        ? validatePassCount
        : isExpressionType(type)
          ? (value: string) => validateExpression(type, value)
          : null;
  if (!validator) return [];
  const requiredMessage =
    type === 'passRatio' ? '请输入通过率' : '请输入固定人数';
  return [
    { required: true, message: requiredMessage, trigger: 'change' },
    {
      validator: async (_rule: Rule, value: string) => {
        const error = validator(value);
        if (error) throw new Error(error);
      },
      trigger: ['change', 'blur'],
    },
  ];
});

const anyNodeSkipRules = computed<Rule[]>(() =>
  form.collaborativeWay === '2'
    ? [
        {
          required: true,
          message: '【票签】必须选择驳到指定节点！',
          trigger: 'change',
        },
      ]
    : [],
);

/** 票签策略变化时重组 nodeRatio（容器负责 collaborativeWay → 0/100/50） */
watch(
  () => [form.nodeRatioType, form.nodeRatioValue],
  () => {
    if (form.nodeRatioType) {
      form.nodeRatio = buildNodeRatio(form.nodeRatioType, form.nodeRatioValue);
    }
  },
);

/** 协作方式切换时回写通过率默认值，避免表单停留旧值触发范围校验（上游仅写画布存在竞态） */
watch(
  () => form.collaborativeWay,
  (n) => {
    if (form.nodeRatioType !== 'passRatio') return;
    if (n === '2' && ['', '0', '100'].includes(form.nodeRatioValue ?? '')) {
      form.nodeRatioValue = '50';
    } else if (n === '1') {
      form.nodeRatioValue = '0';
    } else if (n === '3') {
      form.nodeRatioValue = '100';
    }
  },
);

function handleRatioClear() {
  form.nodeRatioType = '';
  form.nodeRatioValue = '';
  form.nodeRatio = '';
}

/** ADR-05：超时自动审批开启前二次确认（ext.timeout = ISO-8601 时长） */
let lastTimeout = '';
function handleTimeoutBlur() {
  const value = form.ext?.timeout ?? '';
  if (!value || value === lastTimeout) {
    lastTimeout = value;
    return;
  }
  const previous = lastTimeout;
  Modal.confirm({
    title: '开启超时自动审批',
    content: `到达设定时长（${value}）后，系统将以 AUTO_PASS 自动通过该节点并沿审批通过跳转继续流转，无需人工办理。确认开启？`,
    okText: '确认开启',
    cancelText: '取消',
    onOk: () => {
      lastTimeout = value;
    },
    onCancel: () => {
      form.ext.timeout = previous;
    },
  });
}

function handleTabChange(key: number | string) {
  if (key === '2') {
    loadHandlerNames();
  } else if (key === '3') {
    loadListeners();
  }
}

async function loadHandlerNames() {
  const flags = (form.permissionFlag ?? []).filter(Boolean);
  if (flags.length > 0) {
    permissionRows.value = await handlerFeedback(flags);
  } else {
    permissionRows.value = [];
  }
}

async function loadListeners() {
  listeners.value = await listenerList();
}

function addPermission() {
  form.permissionFlag.push('');
  permissionRows.value.push({ storageId: '', handlerName: '' });
}

function delPermission(index: number) {
  form.permissionFlag.splice(index, 1);
  permissionRows.value.splice(index, 1);
}

function handleStorageIdBlur(index: number) {
  form.permissionFlag[index] = permissionRows.value[index]?.storageId ?? '';
}

function openSelectModal() {
  selectModalApi.setData({ selected: permissionRows.value });
  selectModalApi.open();
}

function handleUserSelect(rows: HandlerAuthVo[]) {
  form.permissionFlag = rows.map((row) => row.storageId).filter(Boolean);
  permissionRows.value = rows;
}

function setExtRef(code: string, el: any) {
  if (el) extRefs.value[code] = el;
}

async function loadNodeExt() {
  const extList = await nodeExt();
  const allChilds: ChildNodeVo[] = [];
  for (const item of extList ?? []) {
    allChilds.push(...(item.childs ?? []));
    if (item.type === 1) {
      baseList.value.push(...(item.childs ?? []));
    } else if (item.type === 2 && item.code) {
      extTabs.value.push({ code: item.code, name: item.name ?? item.code });
      buttonList.value[item.code] = item.childs ?? [];
    }
  }
  form.ext = initExtDefaults(form.ext ?? {}, allChilds);
  lastTimeout = form.ext?.timeout ?? '';
}

async function validate(): Promise<boolean> {
  tabsValue.value = '1';
  await nextTick();
  try {
    await formRef.value?.validate();
  } catch {
    return false;
  }
  if (baseList.value.length > 0 && nodeBaseRef.value) {
    if (!(await nodeBaseRef.value.validate())) return false;
  }
  for (const tab of extTabs.value) {
    const extRef = extRefs.value[tab.code];
    if (extRef && !(await extRef.validate())) {
      tabsValue.value = tab.code;
      return false;
    }
  }
  return true;
}

onMounted(() => {
  loadNodeExt();
});

defineExpose({ validate });
</script>

<template>
  <div>
    <Form ref="formRef" :model="form" :disabled="disabled">
      <Tabs v-model:active-key="tabsValue" @change="handleTabChange">
        <TabPane key="1" tab="基础设置" force-render>
          <FormItem label="节点编码" name="nodeCode">
            <Input v-model:value="form.nodeCode" />
          </FormItem>
          <FormItem label="节点名称" name="nodeName">
            <TextArea v-model:value="form.nodeName" :rows="2" />
          </FormItem>
          <FormItem label="协作方式" name="collaborativeWay">
            <RadioGroup v-model:value="form.collaborativeWay">
              <Radio
                v-for="way in wayOptions"
                :key="way.value"
                :value="way.value"
              >
                {{ way.label }}
                <Tooltip :title="way.tip">
                  <QuestionCircleOutlined class="ml-1 opacity-60" />
                </Tooltip>
              </Radio>
            </RadioGroup>
          </FormItem>
          <FormItem
            v-if="form.collaborativeWay === '2'"
            label="票签策略"
            name="nodeRatio"
            :rules="ratioRules"
          >
            <div class="flex gap-2">
              <Select
                v-model:value="form.nodeRatioType"
                :options="ratioTypeOptions"
                placeholder="请选择策略类型"
                class="w-[35%]"
                allow-clear
                @clear="handleRatioClear"
              />
              <Input
                v-model:value="form.nodeRatioValue"
                :placeholder="nodeRatioPlaceholder(form.nodeRatioType)"
                class="min-w-0 flex-1"
              />
            </div>
          </FormItem>
          <FormItem
            label="驳回到指定节点"
            name="anyNodeSkip"
            :rules="anyNodeSkipRules"
          >
            <Select
              v-model:value="form.anyNodeSkip"
              :options="
                filteredNodes.map((node: any) => ({
                  label: node.text?.value ?? node.text ?? node.id,
                  value: node.id,
                }))
              "
              placeholder="请选择驳回目标节点"
              allow-clear
            />
            <div
              v-if="form.collaborativeWay === '2'"
              class="mt-1 text-xs text-red-500"
            >
              【票签】必须选择驳到指定节点！
            </div>
          </FormItem>
          <FormItem label="自定义表单" name="formCustom">
            <RadioGroup v-model:value="form.formCustom">
              <Radio value="N">
                否
                <Tooltip title="填写页面地址：如 system/process/approve">
                  <QuestionCircleOutlined class="ml-1 opacity-60" />
                </Tooltip>
              </Radio>
              <Radio value="Y" disabled>
                是
                <Tooltip
                  title="在线表单设计待立项（S4，见 docs/workflow-bugfix-and-enhancement-plan.md §9）；当前请使用业务表单路径"
                >
                  <QuestionCircleOutlined class="ml-1 opacity-60" />
                </Tooltip>
              </Radio>
            </RadioGroup>
          </FormItem>
          <div
            v-if="nodeEventLabel"
            class="mb-2 rounded border border-dashed px-2 py-1 text-xs opacity-70"
          >
            本节点已配置事件：{{ nodeEventLabel }}。事件配置需在流程 JSON 中维护，设计器暂不提供编辑
            （保存不会丢弃该配置）。
          </div>
          <FormItem
            v-if="form.formCustom !== 'Y'"
            label="表单路径"
            name="formPath"
          >
            <Input
              v-model:value="form.formPath"
              placeholder="请输入审批表单路径"
            />
          </FormItem>
          <div v-if="baseList.length > 0" class="mt-2">
            <Button
              type="link"
              size="small"
              class="px-0"
              @click="baseExtCollapsed = !baseExtCollapsed"
            >
              节点扩展属性（{{ baseList.length }}项）
              {{ baseExtCollapsed ? '展开' : '收起' }}
            </Button>
            <NodeExtList
              v-show="!baseExtCollapsed"
              ref="nodeBaseRef"
              v-model="form.ext"
              :form-list="baseList"
              :disabled="disabled"
            />
          </div>
          <FormItem label="超时自动审批">
            <Input
              v-model:value="form.ext.timeout"
              placeholder="ISO-8601 时长，如 PT12H / P1D（留空不启用）"
              :disabled="disabled"
              @blur="handleTimeoutBlur"
            />
            <div class="mt-1 text-xs opacity-60">
              到点后系统以 AUTO_PASS 自动通过并继续流转（开启需二次确认）
            </div>
          </FormItem>
        </TabPane>
        <TabPane key="2" tab="办理人设置" force-render>
          <div class="flex flex-col gap-2">
            <div
              v-for="(row, index) in permissionRows"
              :key="index"
              class="flex items-center gap-2"
            >
              <Input
                v-model:value="row.storageId"
                placeholder="入库主键"
                class="w-[240px]"
                :disabled="disabled"
                @blur="handleStorageIdBlur(index)"
              />
              <span class="min-w-0 flex-1 truncate">{{ row.handlerName }}</span>
              <Button
                v-if="!disabled"
                type="text"
                danger
                size="small"
                @click="delPermission(index)"
              >
                删除
              </Button>
            </div>
            <div v-if="!disabled" class="flex gap-2">
              <Button dashed class="flex-1" @click="addPermission">
                添加行
              </Button>
              <Button dashed class="flex-1" @click="openSelectModal">
                选择办理人
              </Button>
            </div>
          </div>
        </TabPane>
        <TabPane key="3" tab="监听器" force-render>
          <ListenerRows
            :rows="form.listenerRows ?? []"
            :listeners="listeners"
            :disabled="disabled"
            required
          />
        </TabPane>
        <TabPane
          v-for="tab in extTabs"
          :key="tab.code"
          :tab="`${tab.name}（扩展）`"
          force-render
        >
          <NodeExtList
            :ref="(el: any) => setExtRef(tab.code, el)"
            v-model="form.ext"
            :form-list="buttonList[tab.code] ?? []"
            :disabled="disabled"
          />
        </TabPane>
      </Tabs>
    </Form>
    <SelectModal @finish="handleUserSelect" />
  </div>
</template>
