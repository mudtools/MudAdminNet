<script setup lang="ts">
import {
  computed,
  defineAsyncComponent,
  onBeforeUnmount,
  onMounted,
  ref,
  watch,
} from 'vue';

import { usePreferences } from '@/core/preferences';
import Prism from 'prismjs';

import 'prismjs/components/prism-bash';
import 'prismjs/components/prism-csharp';
import 'prismjs/components/prism-java';
import 'prismjs/components/prism-json';
import 'prismjs/components/prism-python';
import 'prismjs/components/prism-sql';
import 'prismjs/components/prism-typescript';
import 'prismjs/components/prism-yaml';

const props = defineProps<{
  content: string;
  /** 流式中：代码块高亮节流 80ms，结束后立即补一次（D-2） */
  streaming?: boolean;
}>();

/** 异步加载 Markdown 渲染器：对话页首屏不必为它付出体积 */
const XMarkdown = defineAsyncComponent(async () => {
  const mod = await import('@antdv-next/x-markdown');
  return mod.XMarkdown;
});

const { isDark } = usePreferences();
const container = ref<HTMLElement>();
const markdownClass = computed(() =>
  isDark.value ? 'x-markdown-dark' : 'x-markdown-light',
);

let timer: ReturnType<typeof setTimeout> | undefined;
let lastRunAt = 0;
let disposed = false;

/** 给每个代码块补「语言高亮 + 复制按钮」；重复执行是幂等的 */
function decorateCodeBlocks() {
  const root = container.value;
  if (!root || disposed) {
    return;
  }
  root.querySelectorAll('pre').forEach((pre) => {
    const code = pre.querySelector('code');
    if (!code) {
      return;
    }
    const language = [...code.classList]
      .find((name) => name.startsWith('language-'))
      ?.slice('language-'.length);
    if (language && Prism.languages[language]) {
      Prism.highlightElement(code);
    }
    if (pre.querySelector('.chat-code-copy')) {
      return;
    }
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'chat-code-copy';
    button.textContent = '复制';
    button.addEventListener('click', async () => {
      try {
        await navigator.clipboard.writeText(code.textContent ?? '');
        button.textContent = '已复制';
      } catch {
        button.textContent = '复制失败';
      }
      window.setTimeout(() => {
        button.textContent = '复制';
      }, 1500);
    });
    pre.appendChild(button);
  });
}

/** 流式逐帧更新时限制高亮频率，避免每一帧都对整段代码做语法分析 */
function scheduleDecorate() {
  if (disposed) {
    return;
  }
  const gap = 80 - (Date.now() - lastRunAt);
  clearTimeout(timer);
  timer = setTimeout(
    () => {
      lastRunAt = Date.now();
      decorateCodeBlocks();
    },
    Math.max(0, gap),
  );
}

watch(
  () => props.content,
  () => {
    if (props.streaming) {
      scheduleDecorate();
    } else {
      // 结束帧立即渲染并补一次（异步组件首帧可能还没挂载，交给 onMounted 兜底）
      scheduleDecorate();
    }
  },
  { flush: 'post' },
);

onMounted(() => {
  // 异步 Markdown 组件挂载有延迟：短延时补扫一次即可
  window.setTimeout(decorateCodeBlocks, 120);
});

onBeforeUnmount(() => {
  disposed = true;
  clearTimeout(timer);
});

defineExpose({ decorateCodeBlocks });
</script>

<template>
  <div ref="container" class="chat-markdown min-w-0">
    <XMarkdown :class="markdownClass" :content="content" />
  </div>
</template>

<style scoped>
.chat-markdown :deep(pre) {
  position: relative;
}

.chat-markdown :deep(.chat-code-copy) {
  position: absolute;
  top: 6px;
  right: 6px;
  padding: 2px 8px;
  font-size: 12px;
  line-height: 18px;
  color: inherit;
  cursor: pointer;
  background: rgb(127 127 127 / 18%);
  border: none;
  border-radius: 4px;
  opacity: 0;
  transition: opacity 0.15s ease;
}

.chat-markdown :deep(pre:hover .chat-code-copy),
.chat-markdown :deep(.chat-code-copy:focus-visible) {
  opacity: 1;
}

/* 精简的 Prism token 配色：不引入整套主题，浅/深色都可读 */
.chat-markdown :deep(.token.comment),
.chat-markdown :deep(.token.prolog),
.chat-markdown :deep(.token.doctype) {
  color: #6b7280;
}

.chat-markdown :deep(.token.keyword),
.chat-markdown :deep(.token.selector),
.chat-markdown :deep(.token.important) {
  color: #7c3aed;
}

.chat-markdown :deep(.token.string),
.chat-markdown :deep(.token.attr-value) {
  color: #15803d;
}

.chat-markdown :deep(.token.number),
.chat-markdown :deep(.token.boolean) {
  color: #b45309;
}

.chat-markdown :deep(.token.function),
.chat-markdown :deep(.token.class-name) {
  color: #1d4ed8;
}
</style>
