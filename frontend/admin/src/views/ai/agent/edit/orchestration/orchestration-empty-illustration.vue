<script lang="ts" setup>
import { useI18n } from 'vue-i18n';

defineOptions({ name: 'OrchestrationEmptyIllustration' });

const { t } = useI18n();
</script>

<template>
  <svg
    width="680"
    height="240"
    viewBox="0 0 680 240"
    fill="none"
    role="img"
    :aria-label="t('pages.ai.agent.orchestrationDiagramAria')"
  >
    <g stroke="var(--ant-color-primary)" stroke-width="1.6">
      <rect
        x="8"
        y="88"
        width="116"
        height="56"
        rx="10"
        fill="var(--ant-color-primary-bg)"
      />
      <rect
        x="154"
        y="88"
        width="136"
        height="56"
        rx="10"
        fill="var(--ant-color-primary-bg)"
      />
      <rect
        x="320"
        y="24"
        width="216"
        height="192"
        rx="14"
        fill="var(--ant-color-primary-bg)"
        fill-opacity="0.55"
        stroke-dasharray="5 4"
      />
      <rect
        x="564"
        y="88"
        width="108"
        height="56"
        rx="10"
        fill="var(--ant-color-primary-bg)"
      />
    </g>

    <g
      fill="var(--ant-color-bg-container)"
      stroke="var(--ant-color-primary)"
      stroke-opacity="0.45"
    >
      <rect x="338" y="66" width="180" height="36" rx="8" />
      <rect x="338" y="128" width="180" height="36" rx="8" />
    </g>

    <g
      stroke="var(--ant-color-primary)"
      stroke-width="1.8"
      stroke-linecap="round"
      stroke-linejoin="round"
      fill="none"
    >
      <path d="M126 116H148M142 110l6 6-6 6" />
      <path d="M292 116H314M308 110l6 6-6 6" />
      <path d="M538 116H558M552 110l6 6-6 6" />
      <path d="M428 104v18m-5-5 5 5 5-5" />
      <path d="M338 146c-22 0-22-62 0-62m-6-5 6 5-6 5" />
    </g>

    <g
      font-size="12"
      fill="var(--ant-color-text)"
      text-anchor="middle"
      font-weight="600"
    >
      <text x="66" y="111">
        {{ t('pages.ai.agent.orchestrationDiagramBegin') }}
      </text>
      <text x="222" y="111">
        {{ t('pages.ai.agent.orchestrationDiagramRetrieval') }}
      </text>
      <text x="428" y="50" fill="var(--ant-color-primary)">
        {{ t('pages.ai.agent.orchestrationDiagramLoopTitle') }}
      </text>
      <text x="428" y="89" font-weight="500">
        {{ t('pages.ai.agent.orchestrationDiagramThinking') }}
      </text>
      <text x="428" y="151" font-size="11" font-weight="500">
        {{ t('pages.ai.agent.orchestrationDiagramTools') }}
      </text>
      <text x="618" y="111">
        {{ t('pages.ai.agent.orchestrationDiagramMessage') }}
      </text>
    </g>

    <g
      font-size="11"
      fill="var(--ant-color-text-secondary)"
      text-anchor="middle"
    >
      <text x="66" y="129">
        {{ t('pages.ai.agent.orchestrationDiagramQuery') }}
      </text>
      <text x="222" y="129">
        {{ t('pages.ai.agent.orchestrationDiagramRecall') }}
      </text>
      <text x="618" y="129">
        {{ t('pages.ai.agent.orchestrationDiagramAnswer') }}
      </text>
      <text x="428" y="234">
        {{ t('pages.ai.agent.orchestrationDiagramLoopHint') }}
      </text>
    </g>
  </svg>
</template>
