import type { AiChatCitation } from '@mud/contracts/ai';

import type { Ref } from 'vue';

import { onBeforeUnmount, onMounted, ref } from 'vue';

import { resolveCitation } from '@mud/core/ai';

/** 角标选择器：与 @mud/markdown 装饰器输出的 class 保持一致 */
const CITE_SELECTOR = '.mud-md-cite';
/** 悬浮卡根节点选择器：焦点落入卡片内时不收起 */
const HOVER_CARD_SELECTOR = '.citation-hover-card';
/** 移出角标后的宽限期，覆盖移向卡片时的空隙与路径 */
const HIDE_DELAY_MS = 180;

export interface CitationHoverState {
  citation: AiChatCitation;
  /** 1 基引用编号，与正文 [k] 一致 */
  index: number;
  rect: { bottom: number; left: number; top: number };
}

/**
 * 引用角标悬浮卡交互：事件委托命中角标、延迟收起、焦点进出与 Esc 关闭。
 * 所有监听与定时器都由组合式函数统一清理，组件只保留渲染逻辑。
 */
export function useCitationHover(input: {
  citations: () => null | readonly AiChatCitation[] | undefined;
  container: Ref<HTMLElement | undefined>;
  onDetail: (index: number) => void;
}) {
  const hover = ref<CitationHoverState | null>(null);
  let hideTimer: number | undefined;

  function cancelHide() {
    if (hideTimer !== undefined) {
      window.clearTimeout(hideTimer);
      hideTimer = undefined;
    }
  }

  function hideHover() {
    cancelHide();
    hover.value = null;
  }

  /** 延迟收起：给指针从角标移到悬浮卡预留宽限期 */
  function scheduleHide() {
    cancelHide();
    hideTimer = window.setTimeout(() => {
      hideTimer = undefined;
      hideHover();
    }, HIDE_DELAY_MS);
  }

  function resolveHoverTarget(event: Event): HTMLElement | null {
    const target = event.target;
    if (!(target instanceof Element)) {
      return null;
    }
    const el = target.closest(CITE_SELECTOR);
    if (!(el instanceof HTMLElement) || !input.container.value?.contains(el)) {
      return null;
    }
    return el;
  }

  function showHover(el: HTMLElement) {
    const raw = Number(el.dataset.citeIndex);
    const citation = resolveCitation(input.citations() ?? [], raw);
    if (!citation) {
      hideHover();
      return;
    }
    const rect = el.getBoundingClientRect();
    hover.value = {
      citation,
      index: raw,
      rect: { bottom: rect.bottom, left: rect.left, top: rect.top },
    };
  }

  function handleMouseOver(event: MouseEvent) {
    const el = resolveHoverTarget(event);
    if (!el) {
      scheduleHide();
      return;
    }
    cancelHide();
    showHover(el);
  }

  function handleFocusIn(event: FocusEvent) {
    const el = resolveHoverTarget(event);
    if (el) {
      cancelHide();
      showHover(el);
    }
  }

  /** 焦点仍在角标或悬浮卡内（连续 Tab / 点「查看详情」）时不收起 */
  function handleFocusOut(event: FocusEvent) {
    const next =
      event.relatedTarget instanceof Element
        ? event.relatedTarget.closest(
            `${CITE_SELECTOR}, ${HOVER_CARD_SELECTOR}`,
          )
        : null;
    if (!next) {
      hideHover();
    }
  }

  function handleKeyDown(event: KeyboardEvent) {
    if (event.key === 'Escape') {
      hideHover();
    }
  }

  function handleDetail() {
    const current = hover.value;
    if (!current) {
      return;
    }
    hideHover();
    input.onDetail(current.index);
  }

  onMounted(() => {
    window.addEventListener('keydown', handleKeyDown);
  });

  onBeforeUnmount(() => {
    cancelHide();
    window.removeEventListener('keydown', handleKeyDown);
  });

  return {
    cancelHide,
    handleDetail,
    handleFocusIn,
    handleFocusOut,
    handleMouseOver,
    hover,
    scheduleHide,
  };
}
