<script setup lang="ts">
import { ref } from 'vue';

import { Button, Modal, Tag } from 'antdv-next';

defineOptions({ name: 'DesignerCapabilityDialog' });

const open = ref(false);

/**
 * 能力边界清单（W-14）。
 *
 * 文案与 `WorkflowMessages` / `FlowDefinitionRules` 的保存期拒绝文案一一对应，
 * 让用户在设计阶段就能预期"保存会报什么"，而不是设计时不拦、保存才报。
 */
const items = [
  {
    kind: '不支持',
    title: '子流程 / 调用其他流程',
    desc: '一个流程定义只能包含自身的节点，无法调用另一个流程定义。',
  },
  {
    kind: '保存期拒绝',
    title: '并行 / 包容网关在中间节点汇聚',
    desc: '并行与包含分支只能各自直接汇聚到结束节点；汇聚到中间节点后继续流转暂不支持（保存时报「暂不支持并行网关汇聚」）。',
  },
  {
    kind: '保存期拒绝',
    title: '顺签（@sequence 协作方式）',
    desc: '按顺序逐个审批的顺签语义暂不支持，需改用会签 + 票签策略或拆分为多个节点（保存时报「暂不支持顺签」）。',
  },
  {
    kind: '只读透传',
    title: '事件类节点（定时/消息启动、捕获、边界）',
    desc: '后端已支持定时启动、消息启动、定时/消息捕获与边界事件，但设计器不提供编辑 UI；已配置的事件会在保存时原样保留，需要修改请直接编辑流程 JSON。',
  },
  {
    kind: '待立项',
    title: '在线表单（自定义表单）',
    desc: '表单库与在线表单渲染尚未启用，节点「自定义表单」固定为否；当前请使用业务表单路径（业务页面组件）。',
  },
  {
    kind: '待立项',
    title: '抄送人 / 办理人节点',
    desc: '当前只能在办理时临时指定抄送人；设计期抄送节点与「只填单不审批」的办理人节点需要后端新增任务类型，插入面板已做禁用占位。',
  },
  {
    kind: '待立项',
    title: '自动化 / 连接器节点',
    desc: '自动化动作编排与外部连接器需要后端集成能力；当前仅支持节点监听器与只读事件配置。',
  },
  {
    kind: '待立项',
    title: '设计态模拟运行',
    desc: '缺少后端 dry-run 接口，设计器不提供模拟运行入口；请使用预览查看流程结构与节点配置。',
  },
  {
    kind: '待立项',
    title: '字段级表单权限',
    desc: '字段只读/必填需要在线表单元数据；当前仅提供按钮权限与扩展属性配置。',
  },
  {
    kind: '待立项',
    title: '版本对比',
    desc: '支持查看与复制历史版本，暂不提供两个版本之间的差异对比。',
  },
  {
    kind: '限制',
    title: '开始/结束节点唯一',
    desc: '流程必须且只能有一个开始节点与一个结束节点，开始节点只能有一条审批通过跳转。',
  },
  {
    kind: '限制',
    title: '驳回只能回到前置节点',
    desc: '「驳回至」只能选择当前节点的前置审批节点（或默认回到发起人），不支持驳回到任意节点。',
  },
  {
    kind: '注意事项',
    title: '修改节点编码会使已配置事件失效',
    desc: '事件配置按 nodeCode 归属；在设计器里改了节点编码，等同删旧建新，原有事件配置不会被继承。',
  },
  {
    kind: '注意事项',
    title: '已发布流程不可原地编辑',
    desc: '已发布（或已产生实例）的流程定义只能查看；如需变更请复制生成新版本后重新发布。',
  },
  {
    kind: '注意事项',
    title: '节点编码在流程内唯一',
    desc: '同一流程内节点编码不可重复，保存时若重复会直接拒绝。',
  },
];

const KIND_COLOR: Record<string, string> = {
  不支持: 'error',
  保存期拒绝: 'warning',
  只读透传: 'blue',
  待立项: 'default',
  限制: 'orange',
  注意事项: 'default',
};
</script>

<template>
  <div class="inline-flex">
    <!-- 单根节点：views 下的模板由路由 <transition> 包裹，多根会触发 build/vite/plugins/check-transition 报错 -->
    <Button size="small" type="text" @click="open = true">能力边界</Button>
    <Modal
      v-model:open="open"
      :footer="null"
      title="流程设计能力边界"
      width="760px"
    >
      <div class="flex max-h-[60vh] flex-col gap-3 overflow-auto py-1">
        <div
          v-for="(item, index) in items"
          :key="item.title"
          class="border-border rounded-md border border-solid px-3 py-2"
        >
          <div class="flex items-center gap-2">
            <span class="text-sm font-medium"
              >{{ index + 1 }}. {{ item.title }}</span
            >
            <Tag :color="KIND_COLOR[item.kind] ?? 'default'">{{
              item.kind
            }}</Tag>
          </div>
          <div class="text-muted-foreground mt-1 text-xs leading-relaxed">
            {{ item.desc }}
          </div>
        </div>
      </div>
    </Modal>
  </div>
</template>
