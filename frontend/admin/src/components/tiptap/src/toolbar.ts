import type { Ref } from 'vue';

import type {
  ToolbarBlock,
  ToolbarItem,
  ToolbarMark,
  ToolbarNode,
  ToolbarTextAlign,
} from './toolbar-types';

import { computed, ref } from 'vue';

import { cn } from '@mud/foundation';
import { useMudI18n } from '@mud/ui/locales';
import { Editor } from '@tiptap/core';

import { promptString } from './prompts';
import { buildBlockOptions, buildToolbarGroups } from './toolbar-items';
import { safeImageUrl, safeLinkUrl } from './url';

interface ToolbarState {
  align: ToolbarTextAlign;
  block: ToolbarBlock;
  color: string;
  marks: Record<ToolbarMark, boolean>;
  nodes: Record<ToolbarNode, boolean>;
}

interface UseTiptapToolbarOptions {
  getEditor: () => Editor | null;
  isDisabled: () => boolean | undefined;
  isUploading: Ref<boolean>;
}

const defaultToolbarState: ToolbarState = {
  align: '' as ToolbarTextAlign,
  block: 'paragraph' as ToolbarBlock,
  color: '',
  marks: {
    bold: false,
    code: false,
    highlight: false,
    italic: false,
    link: false,
    strike: false,
    underline: false,
  },
  nodes: {
    blockquote: false,
    bulletList: false,
    codeBlock: false,
    orderedList: false,
  },
};

export function useTiptapToolbar(options: UseTiptapToolbarOptions) {
  const { t } = useMudI18n();
  const toolbarState = ref<ToolbarState>(defaultToolbarState);

  const currentBlock = computed(() => {
    return toolbarState.value.block;
  });

  const currentTextColor = computed(() => {
    return toolbarState.value.color;
  });

  const blockOptions = computed(() => buildBlockOptions(t));

  function getCurrentBlock(target: Editor): ToolbarBlock {
    if (target.isActive('heading', { level: 1 })) {
      return 'heading-1';
    }

    if (target.isActive('heading', { level: 2 })) {
      return 'heading-2';
    }

    if (target.isActive('heading', { level: 3 })) {
      return 'heading-3';
    }

    return 'paragraph';
  }

  function getCurrentTextAlign(target: Editor): ToolbarTextAlign {
    if (target.isActive({ textAlign: 'left' })) {
      return 'left';
    }

    if (target.isActive({ textAlign: 'center' })) {
      return 'center';
    }

    if (target.isActive({ textAlign: 'right' })) {
      return 'right';
    }

    return '';
  }

  function syncToolbarState(editor?: Editor) {
    const target = editor ?? options.getEditor();
    if (!target) {
      return;
    }

    toolbarState.value = {
      align: getCurrentTextAlign(target),
      block: getCurrentBlock(target),
      color: (target.getAttributes('textStyle').color as string) || '',
      marks: {
        bold: target.isActive('bold'),
        code: target.isActive('code'),
        highlight: target.isActive('highlight'),
        italic: target.isActive('italic'),
        link: target.isActive('link'),
        strike: target.isActive('strike'),
        underline: target.isActive('underline'),
      },
      nodes: {
        blockquote: target.isActive('blockquote'),
        bulletList: target.isActive('bulletList'),
        codeBlock: target.isActive('codeBlock'),
        orderedList: target.isActive('orderedList'),
      },
    };
  }

  function buttonClass(active: boolean) {
    return cn(
      'inline-flex size-8 shrink-0 items-center justify-center p-0',
      !active && 'text-muted-foreground',
    );
  }

  function isToolbarItemDisabled(item: ToolbarItem) {
    return (
      !!options.isDisabled() ||
      options.isUploading.value ||
      !!item.isDisabled?.()
    );
  }

  function isMarkActive(mark: ToolbarMark) {
    return toolbarState.value.marks[mark];
  }

  function isNodeActive(node: ToolbarNode) {
    return toolbarState.value.nodes[node];
  }

  function isTextAlignActive(align: Exclude<ToolbarTextAlign, ''>) {
    return toolbarState.value.align === align;
  }

  function runCommand(command: (target: Editor) => void) {
    const target = options.getEditor();
    if (!target || options.isDisabled()) {
      return;
    }

    command(target);
    syncToolbarState(target);
  }

  function setBlock(value: ToolbarBlock) {
    runCommand((target) => {
      const chain = target.chain().focus();

      if (value === 'heading-1') {
        chain.setHeading({ level: 1 }).run();
        return;
      }

      if (value === 'heading-2') {
        chain.setHeading({ level: 2 }).run();
        return;
      }

      if (value === 'heading-3') {
        chain.setHeading({ level: 3 }).run();
        return;
      }

      chain.setParagraph().run();
    });
  }

  async function setLink() {
    const target = options.getEditor();
    if (!target || options.isDisabled()) {
      return;
    }

    const previousHref = target.getAttributes('link').href as
      string | undefined;
    const href = await promptString({
      content: t('ui.tiptap.prompts.link'),
      defaultValue: previousHref ?? 'https://',
      title: t('ui.tiptap.prompts.linkTitle'),
    });

    if (href === undefined) {
      return;
    }

    const nextHref = href.trim();
    if (!nextHref) {
      runCommand((target) => {
        target.chain().focus().extendMarkRange('link').unsetLink().run();
      });
      return;
    }

    const hrefUrl = safeLinkUrl(nextHref);
    if (!hrefUrl) {
      window.message.warning(t('ui.tiptap.prompts.linkInvalid'));
      return;
    }

    runCommand((target) => {
      target
        .chain()
        .focus()
        .extendMarkRange('link')
        .setLink({ href: hrefUrl })
        .run();
    });
  }

  function getColorValue(value: unknown, css?: string) {
    if (css?.trim()) {
      return css.trim();
    }

    if (typeof value === 'string') {
      return value.trim();
    }

    if (typeof value === 'object' && value !== null) {
      const color = value as {
        toCssString?: () => string;
        toHexString?: () => string;
      };

      return color.toCssString?.() || color.toHexString?.() || '';
    }

    return '';
  }

  function setTextColor(value: unknown, css?: string) {
    const color = getColorValue(value, css);
    if (!color) {
      return;
    }

    runCommand((target) => {
      target.chain().focus().setMark('textStyle', { color }).run();
    });
  }

  function unsetTextColor() {
    runCommand((target) => {
      target.chain().focus().unsetMark('textStyle').run();
    });
  }

  async function insertImageByUrl() {
    const src = await promptString({
      content: t('ui.tiptap.prompts.image'),
      defaultValue: 'https://',
      title: t('ui.tiptap.prompts.imageTitle'),
    });

    if (src === undefined) {
      return;
    }

    const nextSrc = safeImageUrl(src);
    if (!nextSrc) {
      if (src.trim()) {
        window.message.warning(t('ui.tiptap.prompts.imageUrlInvalid'));
      }
      return;
    }

    runCommand((target) => {
      target.chain().focus().setImage({ src: nextSrc }).run();
    });
  }

  const toolbarGroups = computed(() =>
    buildToolbarGroups({
      getCurrentTextColor: () => currentTextColor.value,
      insertImageByUrl,
      isMarkActive,
      isNodeActive,
      isTextAlignActive,
      runCommand,
      setLink,
      t,
    }),
  );

  return {
    blockOptions,
    buttonClass,
    currentBlock,
    currentTextColor,
    isToolbarItemDisabled,
    runCommand,
    setBlock,
    setTextColor,
    syncToolbarState,
    toolbarGroups,
    unsetTextColor,
  };
}
