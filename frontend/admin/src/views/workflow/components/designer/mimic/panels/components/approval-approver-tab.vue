<script setup lang="ts">
import { computed, ref } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Button, Input, RadioGroup, Select, Tag } from 'antdv-next';

import PersonRuleMenu from '../../components/PersonRuleMenu.vue';
import { useApprovalNodeContext } from '../../composables/approval-node-context';

const ctx = useApprovalNodeContext();
const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

/** 默认只暴露高频三种审批方式，票签收进「更多审批方式」。 */
const moreApprovalOpen = ref(false);

const collaborativeOptions = computed(() => {
  const options = [
    {
      label: t('pages.workflow.mimic.approvalPanel.countersign'),
      value: 'countersign',
    },
    {
      label: t('pages.workflow.mimic.approvalPanel.orSign'),
      value: 'or',
    },
    {
      label: t('pages.workflow.mimic.approvalPanel.sequence'),
      value: 'sequence',
    },
  ];
  // 当前值是票签时强制可见，避免选中项在折叠后“消失”。
  if (moreApprovalOpen.value || ctx.collaborativeWay === 'vote') {
    options.push({
      label: t('pages.workflow.mimic.approvalPanel.vote'),
      value: 'vote',
    });
  }
  return options;
});

function toggleMoreApproval() {
  moreApprovalOpen.value = !moreApprovalOpen.value;
}
</script>

<template>
  <div class="flex flex-col gap-4 pt-1">
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.approvalPanel.approvalType')
      }}</span>
      <template v-if="!ctx.isTimeoutApproval">
        <span class="text-muted-foreground text-xs">{{
          $t('pages.workflow.mimic.approvalPanel.manualDesc')
        }}</span>
        <div>
          <Button
            size="small"
            :disabled="ctx.disabled"
            @click="ctx.handleApprovalType('timeout')"
          >
            {{ $t('pages.workflow.mimic.approvalPanel.enableTimeout') }}
          </Button>
        </div>
      </template>
      <template v-else>
        <Input
          v-model:value="ctx.ext.timeout"
          size="small"
          :disabled="ctx.disabled"
          :placeholder="
            $t('pages.workflow.mimic.approvalPanel.timeoutPlaceholder')
          "
          @blur="ctx.handleTimeoutBlur"
        />
        <div class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.approvalPanel.timeoutAction')
          }}</span>
          <Select
            :value="ctx.timeoutAction"
            :options="ctx.timeoutActionOptions"
            size="small"
            :disabled="ctx.disabled"
            @update:value="ctx.changeTimeoutAction"
          />
          <span class="text-muted-foreground text-xs">
            {{ ctx.timeoutActionDescription() }}
          </span>
        </div>
        <div
          v-if="ctx.timeoutAction === 'transferTo'"
          class="flex flex-col gap-1"
        >
          <Input
            v-model:value="ctx.timeoutTransferTo"
            size="small"
            :disabled="ctx.disabled"
            :status="ctx.timeoutActionError ? 'error' : undefined"
            :placeholder="
              $t(
                'pages.workflow.mimic.approvalPanel.timeoutTransferPlaceholder',
              )
            "
          />
        </div>
        <span v-if="ctx.timeoutActionError" class="text-destructive text-xs">
          {{ ctx.timeoutActionError }}
        </span>
        <div class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">{{
            $t('pages.workflow.mimic.approvalPanel.remind')
          }}</span>
          <Select
            v-model:value="ctx.remindValues"
            :options="ctx.remindOptions"
            mode="tags"
            size="small"
            :disabled="ctx.disabled"
            :placeholder="
              $t('pages.workflow.mimic.approvalPanel.remindPlaceholder')
            "
          />
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.workflow.mimic.approvalPanel.remindHint') }}
          </span>
        </div>
        <div>
          <Button
            size="small"
            danger
            :disabled="ctx.disabled"
            @click="ctx.handleApprovalType('manual')"
          >
            {{ $t('pages.workflow.mimic.approvalPanel.disableTimeout') }}
          </Button>
        </div>
      </template>
    </div>

    <div class="flex flex-col gap-2">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.approvalPanel.approver')
      }}</span>
      <PersonRuleMenu
        :disabled="ctx.disabled"
        :field-descriptors="ctx.fieldDescriptors"
        :selected="ctx.flags"
        @add="ctx.addRuleFlag"
        @level="ctx.openLevelDialog"
        @pick="ctx.openSelect"
      />
      <div class="flex flex-wrap items-center gap-1">
        <Tag
          v-for="(flag, index) in ctx.flags"
          :key="`${flag}-${index}`"
          :closable="!ctx.disabled"
          @close="ctx.removeFlag(index)"
        >
          {{ ctx.permissionLabel(flag) }}
        </Tag>
        <span v-if="ctx.flags.length === 0" class="text-xs text-red-500">
          {{ $t('pages.workflow.mimic.approvalPanel.noApprover') }}
        </span>
      </div>
      <div v-if="!ctx.disabled" class="flex gap-2">
        <Button size="small" type="primary" @click="ctx.openSelect()">
          {{ $t('pages.workflow.mimic.approvalPanel.addApprover') }}
        </Button>
      </div>
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs">{{
          $t('pages.workflow.mimic.approvalPanel.allowSelf')
        }}</span>
        <RadioGroup
          :value="ctx.allowSelf ? 'allow' : 'deny'"
          option-type="button"
          button-style="solid"
          :disabled="ctx.disabled"
          :options="[
            {
              label: $t('pages.workflow.mimic.approvalPanel.deny'),
              value: 'deny',
            },
            {
              label: $t('pages.workflow.mimic.approvalPanel.allow'),
              value: 'allow',
            },
          ]"
          @update:value="
            (value: unknown) => (ctx.allowSelf = value === 'allow')
          "
        />
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.workflow.mimic.approvalPanel.allowSelfHint') }}
        </span>
      </div>
      <span v-if="ctx.permissionError" class="text-xs text-red-500">
        {{ ctx.permissionError }}
      </span>
    </div>

    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.approvalPanel.multiApprove')
      }}</span>
      <RadioGroup
        v-model:value="ctx.collaborativeWay"
        :disabled="ctx.disabled"
        option-type="button"
        button-style="solid"
        :options="collaborativeOptions"
      />
      <button
        v-if="!ctx.disabled"
        type="button"
        class="text-primary self-start text-xs"
        @click="toggleMoreApproval"
      >
        {{
          moreApprovalOpen
            ? $t('pages.workflow.mimic.approvalPanel.lessApproval')
            : $t('pages.workflow.mimic.approvalPanel.moreApproval')
        }}
      </button>
      <span v-if="moreApprovalOpen" class="text-muted-foreground text-xs">
        {{ $t('pages.workflow.mimic.approvalPanel.advancedApprovalHint') }}
      </span>
    </div>

    <div v-if="ctx.collaborativeWay === 'vote'" class="flex flex-col gap-2">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.approvalPanel.voteStrategy')
      }}</span>
      <Select
        v-model:value="ctx.voteType"
        :options="ctx.voteTypeOptions"
        :disabled="ctx.disabled"
      />
      <Input
        v-model:value="ctx.voteValue"
        :disabled="ctx.disabled"
        :status="ctx.voteError ? 'error' : undefined"
        :placeholder="
          ctx.voteType === 'ratio'
            ? $t('pages.workflow.mimic.approvalPanel.voteRatioPlaceholder')
            : ctx.voteType === 'expression'
              ? $t(
                  'pages.workflow.mimic.approvalPanel.voteExpressionPlaceholder',
                )
              : $t('pages.workflow.mimic.approvalPanel.votePositiveInteger')
        "
      />
      <span v-if="ctx.voteError" class="text-xs text-red-500">
        {{ ctx.voteError }}
      </span>
    </div>

    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.approvalPanel.rejectTo')
      }}</span>
      <Select
        v-model:value="ctx.rejectTo"
        :options="ctx.rejectOptions"
        :disabled="ctx.disabled"
        allow-clear
        :placeholder="
          $t('pages.workflow.mimic.approvalPanel.rejectPlaceholder')
        "
      />
    </div>
  </div>
</template>
