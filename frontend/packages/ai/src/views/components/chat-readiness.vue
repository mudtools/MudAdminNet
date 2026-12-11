<script setup lang="ts">
import { computed } from 'vue';

import { Button, Empty } from 'antdv-next';

/**
 * 对话页就绪引导态（缺模型 / 缺已发布智能体两种未就绪原因）：
 * 后端语义（AiRuntimeInfoProvider）——`enabled = Ai:Enabled 总开关 && 有启用模型`，
 * 已发布智能体是可选增强（不阻塞对话），但产品上「完整可用」需要两者都就绪。
 * 文案与主行动按权限分叉：能自己配置的直接给入口，否则降级为求助 + 刷新。
 */
const props = defineProps<{
  /** 能否自行编辑智能体（ai:agent:edit） */
  canManageAgents?: boolean;
  /** 能否自行配置模型（ai:model:list） */
  canManageModels?: boolean;
  /** 平台是否注入了智能体管理入口（未注入的端不展示按钮） */
  canOpenAgentConfig?: boolean;
  /** 平台是否注入了模型配置入口（未注入的端不展示按钮） */
  canOpenModelConfig?: boolean;
  /** 未就绪原因：缺可用模型（含总开关关闭）/ 缺已发布智能体 */
  reason: 'no-agent' | 'no-model';
}>();

const emit = defineEmits<{
  openAgentConfig: [];
  openModelConfig: [];
  /** 无权限时重新拉取 /ai/config，就绪即自动恢复 */
  refresh: [];
  /** 缺智能体时用户选择先体验默认编排的基础对话（不阻塞，但非完整体验） */
  useBasicChat: [];
}>();

const canGoModelConfig = computed(
  () => props.canManageModels === true && props.canOpenModelConfig === true,
);

const canGoAgentConfig = computed(
  () => props.canManageAgents === true && props.canOpenAgentConfig === true,
);

/** 引导态主图：缺模型看引擎（cpu），缺智能体看助手（bot） */
const reasonIcon = computed(() =>
  props.reason === 'no-model' ? 'icon-[lucide--cpu]' : 'icon-[lucide--bot]',
);
</script>

<template>
  <div class="flex h-full items-center justify-center py-16">
    <Empty
      :description="
        reason === 'no-model' ? 'AI 助手尚未就绪' : '还没有可用的智能体'
      "
    >
      <template #image>
        <span class="text-muted-foreground text-6xl" :class="reasonIcon"></span>
      </template>
      <div class="text-muted-foreground mt-2 max-w-[560px] text-sm leading-6">
        <template v-if="reason === 'no-model'">
          <template v-if="canGoModelConfig">
            <div>AI 对话需要至少一个已启用的对话模型，请完成以下配置：</div>
            <div>① 在「AI 模型配置」中确认 AI 总开关已开启；</div>
            <div>② 添加并启用至少一个对话模型，完成后刷新本页即可使用。</div>
          </template>
          <template v-else>
            <div>AI 能力尚未由管理员启用。</div>
            <div>请联系管理员开启 AI 总开关并启用对话模型。</div>
          </template>
        </template>
        <template v-else>
          <div>对话模型已就绪，但尚未发布可使用的智能体。</div>
          <div>发布一个智能体并绑定已启用模型后，即可获得完整的对话能力。</div>
        </template>
      </div>
      <!-- 主行动：有配置权限给直达入口，无权限给刷新重试（重新拉 /ai/config，就绪即自动恢复） -->
      <Button
        v-if="reason === 'no-model' && canGoModelConfig"
        class="mt-3"
        type="primary"
        @click="emit('openModelConfig')"
      >
        <template #icon>
          <span class="icon-[lucide--settings] size-3.5"></span>
        </template>
        前往 AI 模型配置
      </Button>
      <Button
        v-else-if="reason === 'no-model'"
        class="mt-3"
        @click="emit('refresh')"
      >
        <template #icon>
          <span class="icon-[lucide--refresh-cw] size-3.5"></span>
        </template>
        刷新重试
      </Button>
      <Button
        v-else-if="canGoAgentConfig"
        class="mt-3"
        type="primary"
        @click="emit('openAgentConfig')"
      >
        <template #icon>
          <span class="icon-[lucide--bot] size-3.5"></span>
        </template>
        前往智能体管理
      </Button>
      <div v-else class="text-muted-foreground mt-2 text-xs">
        请联系管理员在「AI 智能体」中发布
      </div>
      <!-- 次级出路：缺智能体不阻塞对话（后端默认编排可用），但不作为默认推荐 -->
      <Button
        v-if="reason === 'no-agent'"
        class="mt-2"
        size="small"
        type="link"
        @click="emit('useBasicChat')"
      >
        先直接体验基础对话
      </Button>
    </Empty>
  </div>
</template>
