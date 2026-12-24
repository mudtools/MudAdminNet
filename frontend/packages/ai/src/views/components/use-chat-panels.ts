import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue';

/**
 * 操作区三类浮层（更多菜单 / 点踩原因 / 消息详情）的开关与全局监听：
 * - 点击外部关闭并把焦点还给触发按钮；
 * - Esc 关闭；菜单打开时支持上下键在菜单项间移动。
 * 更多菜单 Teleport 到 body 并按触发按钮 fixed 定位，避免被消息列表 overflow-y-auto 裁剪。
 */
export function useChatPanels() {
  const rootRef = ref<HTMLElement>();
  const dislikeRef = ref<HTMLButtonElement>();
  const moreRef = ref<HTMLButtonElement>();
  const menuRef = ref<HTMLElement>();
  const menuStyle = ref<Record<string, string>>({});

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

  function updateMenuPosition() {
    const trigger = moreRef.value;
    const menu = menuRef.value;
    if (!trigger) {
      return;
    }
    const rect = trigger.getBoundingClientRect();
    const width = menu?.offsetWidth || 176;
    const height = menu?.offsetHeight || 160;
    const gap = 4;
    const margin = 8;
    const left = Math.min(
      Math.max(margin, rect.left),
      Math.max(margin, window.innerWidth - width - margin),
    );
    let top = rect.bottom + gap;
    // 下方空间不足且上方可容纳时向上展开，避免菜单超出视口底部
    if (top + height > window.innerHeight - margin) {
      const aboveTop = rect.top - height - gap;
      if (aboveTop >= margin) {
        top = aboveTop;
      }
    }
    menuStyle.value = {
      left: `${Math.round(left)}px`,
      top: `${Math.round(top)}px`,
      zIndex: '1050',
    };
  }

  function toggleMenu(trigger?: HTMLElement) {
    if (menuOpen.value) {
      closePanels();
      return;
    }
    closePanels();
    lastTrigger = trigger ?? moreRef.value ?? null;
    updateMenuPosition();
    menuOpen.value = true;
    void nextTick(() => {
      updateMenuPosition();
      menuRef.value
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
    if (
      target &&
      (rootRef.value?.contains(target) || menuRef.value?.contains(target))
    ) {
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
      menuRef.value?.querySelectorAll<HTMLElement>('[role="menuitem"]') ?? [],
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

  watch(menuOpen, (open) => {
    if (open) {
      window.addEventListener('resize', updateMenuPosition);
      document.addEventListener('scroll', updateMenuPosition, true);
    } else {
      window.removeEventListener('resize', updateMenuPosition);
      document.removeEventListener('scroll', updateMenuPosition, true);
    }
  });

  onBeforeUnmount(() => {
    document.removeEventListener('pointerdown', handlePointerDown, true);
    document.removeEventListener('keydown', handleKeydown, true);
    window.removeEventListener('resize', updateMenuPosition);
    document.removeEventListener('scroll', updateMenuPosition, true);
  });

  return {
    rootRef,
    dislikeRef,
    moreRef,
    menuRef,
    menuStyle,
    menuOpen,
    draftOpen,
    detailOpen,
    closePanels,
    toggleMenu,
    openDetail,
    openDraftPanel,
  };
}
