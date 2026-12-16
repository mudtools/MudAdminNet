<script setup lang="ts">
import { Button, Input, RadioGroup, Select, Tag } from 'antdv-next';

import PersonRuleMenu from '../../components/PersonRuleMenu.vue';
import { useApprovalNodeContext } from '../../composables/approval-node-context';

const ctx = useApprovalNodeContext();
</script>

<template>
  <div class="flex flex-col gap-4 pt-1">
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.approvalPanel.approvalType')
      }}</span>
      <RadioGroup
        :value="ctx.isTimeoutApproval ? 'timeout' : 'manual'"
        option-type="button"
        button-style="solid"
        :disabled="ctx.disabled"
        :options="[
          {
            label: $t('pages.workflow.mimic.approvalPanel.manual'),
            value: 'manual',
          },
          {
            label: $t('pages.workflow.mimic.approvalPanel.timeout'),
            value: 'timeout',
          },
        ]"
        @update:value="
          (value: unknown) =>
            ctx.handleApprovalType(value as 'manual' | 'timeout')
        "
      />
      <Input
        v-if="ctx.isTimeoutApproval"
        v-model:value="ctx.ext.timeout"
        size="small"
        :disabled="ctx.disabled"
        :placeholder="
          $t('pages.workflow.mimic.approvalPanel.timeoutPlaceholder')
        "
        @blur="ctx.handleTimeoutBlur"
      />
      <div v-if="ctx.isTimeoutApproval" class="flex flex-col gap-1">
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
      <div v-if="ctx.isTimeoutApproval && ctx.timeoutAction === 'transferTo'">
        <Input
          v-model:value="ctx.timeoutTransferTo"
          size="small"
          :disabled="ctx.disabled"
          :status="ctx.timeoutActionError ? 'error' : undefined"
          :placeholder="
            $t('pages.workflow.mimic.approvalPanel.timeoutTransferPlaceholder')
          "
        />
      </div>
      <span v-if="ctx.timeoutActionError" class="text-destructive text-xs">
        {{ ctx.timeoutActionError }}
      </span>
      <div v-if="ctx.isTimeoutApproval" class="flex flex-col gap-1">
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
        :options="[
          {
            label: $t('pages.workflow.mimic.approvalPanel.orSign'),
            value: 'or',
          },
          {
            label: $t('pages.workflow.mimic.approvalPanel.countersign'),
            value: 'countersign',
          },
          {
            label: $t('pages.workflow.mimic.approvalPanel.vote'),
            value: 'vote',
          },
          {
            label: $t('pages.workflow.mimic.approvalPanel.sequence'),
            value: 'sequence',
          },
        ]"
      />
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
