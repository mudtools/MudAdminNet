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
    kind: '已支持',
    title: '并行 / 包容网关在中间节点汇聚',
    desc: '并行/包容分支处理完后在同类型汇聚网关按到达计数合并：并行要求所有分支到达，包容只等已命中分支；分支内可再嵌套分支，退回与流程终止会清理等待。',
  },
  {
    kind: '已支持',
    title: '顺签（@sequence 协作方式）',
    desc: '节点可配置顺签：多名办理人按配置顺序依次审批，前一位通过后才轮到下一位，任务始终保持一条待办；任一办理人驳回即结束串行链路。',
  },
  {
    kind: '只读透传',
    title: '事件类节点（定时/消息启动、捕获、边界）',
    desc: '后端已支持定时启动、消息启动、定时/消息捕获与边界事件，但设计器不提供编辑 UI；已配置的事件会在保存时原样保留，需要修改请直接编辑流程 JSON。',
  },
  {
    kind: '已支持',
    title: '在线表单（自定义表单）',
    desc: '工作流 → 表单库支持在线表单设计、发布与版本管理；流程定义和节点均可绑定在线表单，发起/审批时按表单 JSON 渲染。',
  },
  {
    kind: '已支持',
    title: '抄送人 / 办理人节点',
    desc: '抄送节点经过时自动通知并写入抄送记录，不产生待办；办理人节点产生待办但只能提交表单，不能审批或退回。',
  },
  {
    kind: '已支持',
    title: '自动化 / 连接器节点',
    desc: '支持 HTTP 连接器、设置流程变量、发送站内消息三类动作；HTTP 仅允许 http/https 且禁止内网/回环地址，任一动作失败即回滚。',
  },
  {
    kind: '已支持',
    title: '设计态模拟运行',
    desc: '可按输入变量只读推演路径、命中的分支条件与各节点办理人，不产生真实任务；需先保存流程。',
  },
  {
    kind: '已支持',
    title: '字段级表单权限',
    desc: '节点可配置字段级「可编辑/只读/隐藏」，随任务表单加载接口下发；字段键需与所绑定表单的字段一致（在线表单从表单字段元数据中选取）。',
  },
  {
    kind: '已支持',
    title: '版本对比',
    desc: '支持当前文档与历史版本的结构化只读对比（流程属性、节点、分支条件）；不支持合并或回滚写入。',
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
  已支持: 'green',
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
