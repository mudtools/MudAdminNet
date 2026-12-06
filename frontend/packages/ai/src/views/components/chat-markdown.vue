<script setup lang="ts">
/*
 * 渲染结果由 @mud/markdown 在 html:false + 协议白名单下生成，不接受外部 HTML。
 * 模板须保持单根（外层包裹 <transition>），故 v-html 的 eslint 禁用放在此处的文件级作用域。
 */
/* eslint-disable vue/no-v-html */
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue';

import { createChatMarkdown, normalizeStreamingMarkdown } from '@mud/markdown';
import Prism from 'prismjs';

import 'prismjs/components/prism-bash';
import 'prismjs/components/prism-csharp';
import 'prismjs/components/prism-java';
import 'prismjs/components/prism-json';
import 'prismjs/components/prism-python';
import 'prismjs/components/prism-sql';
import 'prismjs/components/prism-typescript';
import 'prismjs/components/prism-yaml';

/**
 * PC / 业务端对话 Markdown（PRD-08 §4.6 阶段二）：
 * 解析与安全策略统一由 `@mud/markdown` 提供，本组件只保留 PC 侧的
 * Prism 语法高亮、代码块复制与表格横向滚动，保证与 APP 渲染语义一致。
 */
const props = defineProps<{
  content: string;
  /** 流式中：解析与高亮都节流到 80ms，结束后立即补一次 */
  streaming?: boolean;
}>();

const renderer = createChatMarkdown();
const container = ref<HTMLElement>();
const html = ref('');

let frame: null | number = null;
let timer: ReturnType<typeof setTimeout> | undefined;
let lastRunAt = 0;
let disposed = false;

function paint() {
  if (disposed) {
    return;
  }
  html.value = props.content
    ? renderer.render(normalizeStreamingMarkdown(props.content))
    : '';
}

/** 流式增量合并到下一帧，并限制为最多 80ms 重新解析一次 */
function schedule() {
  if (disposed) {
    return;
  }
  if (!props.streaming) {
    clearTimeout(timer);
    paint();
    return;
  }
  if (frame !== null) {
    return;
  }
  frame = requestAnimationFrame(() => {
    frame = null;
    const gap = 80 - (Date.now() - lastRunAt);
    clearTimeout(timer);
    timer = setTimeout(
      () => {
        lastRunAt = Date.now();
        paint();
      },
      Math.max(0, gap),
    );
  });
}

/** 代码块补 Prism 高亮与复制按钮、表格包横向滚动容器；重复执行幂等 */
function decorate() {
  const root = container.value;
  if (!root || disposed) {
    return;
  }
  root.querySelectorAll('table').forEach((table) => {
    if (table.parentElement?.classList.contains('chat-table-wrap')) {
      return;
    }
    const wrapper = document.createElement('div');
    wrapper.className = 'chat-table-wrap';
    table.replaceWith(wrapper);
    wrapper.append(table);
  });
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
        await copyText(code.textContent ?? '');
        button.textContent = '已复制';
      } catch {
        button.textContent = '复制失败';
      }
      window.setTimeout(() => {
        button.textContent = '复制';
      }, 1500);
    });
    pre.append(button);
  });
}

/** 原生 WebView / 内网 HTTP 下没有 Clipboard API：回退到 execCommand */
async function copyText(text: string) {
  if (navigator.clipboard?.writeText) {
    await navigator.clipboard.writeText(text);
    return;
  }
  const area = document.createElement('textarea');
  area.value = text;
  area.setAttribute('readonly', 'readonly');
  area.style.position = 'fixed';
  area.style.opacity = '0';
  document.body.append(area);
  area.select();
  const copied = document.execCommand('copy');
  area.remove();
  if (!copied) {
    throw new Error('当前环境不支持复制，请手动选择文本');
  }
}

watch(() => props.content, schedule, { flush: 'post' });

watch(
  html,
  () => {
    void nextTick(decorate);
  },
  { flush: 'post' },
);

onMounted(() => {
  paint();
  void nextTick(decorate);
});

onBeforeUnmount(() => {
  disposed = true;
  if (frame !== null) {
    cancelAnimationFrame(frame);
    frame = null;
  }
  clearTimeout(timer);
});
</script>

<template>
  <div ref="container" class="chat-markdown min-w-0" v-html="html"></div>
</template>

<style scoped>
.chat-markdown {
  font-size: 14px;
  line-height: 1.7;
  color: hsl(var(--foreground));
  overflow-wrap: anywhere;
}

.chat-markdown :deep(> :first-child) {
  margin-top: 0;
}

.chat-markdown :deep(> :last-child) {
  margin-bottom: 0;
}

.chat-markdown :deep(p) {
  margin: 0 0 8px;
}

.chat-markdown :deep(h1),
.chat-markdown :deep(h2),
.chat-markdown :deep(h3),
.chat-markdown :deep(h4),
.chat-markdown :deep(h5),
.chat-markdown :deep(h6) {
  margin: 12px 0 4px;
  font-weight: 600;
  line-height: 1.35;
}

.chat-markdown :deep(h1) {
  font-size: 18px;
}

.chat-markdown :deep(h2) {
  font-size: 16px;
}

.chat-markdown :deep(h3),
.chat-markdown :deep(h4),
.chat-markdown :deep(h5),
.chat-markdown :deep(h6) {
  font-size: 14px;
}

.chat-markdown :deep(ul),
.chat-markdown :deep(ol) {
  padding-left: 20px;
  margin: 0 0 8px;
}

.chat-markdown :deep(li) {
  margin: 2px 0;
}

.chat-markdown :deep(a) {
  color: hsl(var(--primary));
  overflow-wrap: anywhere;
  text-decoration: underline;
}

.chat-markdown :deep(.mud-md-link-unsafe) {
  color: inherit;
  text-decoration: none;
}

.chat-markdown :deep(.mud-md-image) {
  display: inline-flex;
  padding: 0 4px;
  font-size: 12px;
  color: hsl(var(--muted-foreground));
  text-decoration: none;
  border: 1px dashed hsl(var(--border));
  border-radius: 4px;
}

.chat-markdown :deep(code) {
  padding: 1px 4px;
  font-family: ui-monospace, sfmono-regular, menlo, consolas, monospace;
  font-size: 0.92em;
  background: hsl(var(--accent));
  border-radius: 4px;
}

.chat-markdown :deep(pre) {
  position: relative;
  padding: 12px;
  margin: 0 0 8px;
  overflow-x: auto;
  background: hsl(var(--accent));
  border-radius: 6px;
}

.chat-markdown :deep(pre code) {
  padding: 0;
  font-size: 12px;
  background: transparent;
}

.chat-markdown :deep(.chat-table-wrap) {
  margin: 0 0 8px;
  overflow-x: auto;
}

.chat-markdown :deep(table) {
  width: 100%;
  font-size: 12px;
  border-collapse: collapse;
}

.chat-markdown :deep(th),
.chat-markdown :deep(td) {
  padding: 4px 8px;
  text-align: left;
  white-space: nowrap;
  border: 1px solid hsl(var(--border));
}

.chat-markdown :deep(th) {
  font-weight: 600;
  background: hsl(var(--accent));
}

.chat-markdown :deep(blockquote) {
  padding: 4px 12px;
  margin: 0 0 8px;
  color: hsl(var(--muted-foreground));
  border-left: 3px solid hsl(var(--border));
}

.chat-markdown :deep(hr) {
  height: 1px;
  margin: 12px 0;
  background: hsl(var(--border));
  border: 0;
}

.chat-markdown :deep(.mud-md-truncated) {
  margin: 8px 0 0;
  font-size: 12px;
  color: hsl(var(--muted-foreground));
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

@media (hover: none) {
  .chat-markdown :deep(.chat-code-copy) {
    opacity: 1;
  }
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
