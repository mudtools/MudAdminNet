import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue';

/**
 * 操作区三类浮层（更多菜单 / 点踩原因 / 消息详情）的开关与全局监听：
 * - 点击外部关闭并把焦点还给触发按钮；
 * - Esc 关闭；菜单打开时支持上下键在菜单项间移动。
 */
export function useChatPanels() {
  const rootRef = ref<HTMLElement>();
  const dislikeRef = ref<HTMLButtonElement>();
  const moreRef = ref<HTMLButtonElement>();

  const menuOpen = ref(false);
  const draftOpen = ref(false);
  const detailOpen = ref(false);
  /** 打开面板的触发按钮，用于关闭后焦点回归（FR-9.2） */
  let lastTrigger: HTMLElement | null = null;

  const panelsOpen = computed(
    () => menuOpen.value || draftOpen.value || detailOpen.value,
  );

  function closePanels() {
    menuOpen.value = false;
    draftOpen.value = false;
    detailOpen.value = false;
  }

  function toggleMenu(trigger?: HTMLElement) {
    if (menuOpen.value) {
      closePanels();
      return;
    }
    closePanels();
    lastTrigger = trigger ?? moreRef.value ?? null;
    menuOpen.value = true;
    void nextTick(() => {
      rootRef.value
        ?.querySelectorAll<HTMLElement>('[role="menuitem"]')[0]
        ?.focus();
    });
  }

  function openDetail(trigger?: HTMLElement) {
    closePanels();
    lastTrigger = trigger ?? moreRef.value ?? null;
    detailOpen.value = true;
  }

  /** 展开点踩原因浮层（首次只进选中态，不落库） */
  function openDraftPanel(trigger?: HTMLElement) {
    closePanels();
    lastTrigger = trigger ?? dislikeRef.value ?? null;
    draftOpen.value = true;
  }

  function handlePointerDown(event: PointerEvent) {
    const target = event.target as Node | null;
    if (target && rootRef.value?.contains(target)) {
      return;
    }
    closePanels();
    lastTrigger?.focus();
  }

  function handleKeydown(event: KeyboardEvent) {
    if (event.key === 'Escape') {
      event.preventDefault();
      closePanels();
      lastTrigger?.focus();
      return;
    }
    if (!menuOpen.value) {
      return;
    }
    if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp') {
      return;
    }
    const items = Array.from(
      rootRef.value?.querySelectorAll<HTMLElement>('[role="menuitem"]') ?? [],
    );
    if (items.length === 0) {
      return;
    }
    event.preventDefault();
    const index = items.indexOf(document.activeElement as HTMLElement);
    const step = event.key === 'ArrowDown' ? 1 : -1;
    const next = (index + step + items.length) % items.length;
    items[next]?.focus();
  }

  watch(panelsOpen, (open) => {
    if (open) {
      document.addEventListener('pointerdown', handlePointerDown, true);
      document.addEventListener('keydown', handleKeydown, true);
    } else {
      document.removeEventListener('pointerdown', handlePointerDown, true);
      document.removeEventListener('keydown', handleKeydown, true);
    }
  });

  onBeforeUnmount(() => {
    document.removeEventListener('pointerdown', handlePointerDown, true);
    document.removeEventListener('keydown', handleKeydown, true);
  });

  return {
    rootRef,
    dislikeRef,
    moreRef,
    menuOpen,
    draftOpen,
    detailOpen,
    closePanels,
    toggleMenu,
    openDetail,
    openDraftPanel,
  };
}
