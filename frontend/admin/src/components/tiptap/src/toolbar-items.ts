import type { MudTranslate } from '@mud/ui/locales';
import type { Editor } from '@tiptap/core';

import type {
  ToolbarBlock,
  ToolbarItem,
  ToolbarMark,
  ToolbarNode,
  ToolbarTextAlign,
} from './toolbar-types';

export interface ToolbarGroupDependencies {
  getCurrentTextColor: () => string;
  insertImageByUrl: () => Promise<void> | void;
  isMarkActive: (mark: ToolbarMark) => boolean;
  isNodeActive: (node: ToolbarNode) => boolean;
  isTextAlignActive: (align: Exclude<ToolbarTextAlign, ''>) => boolean;
  runCommand: (command: (target: Editor) => void) => void;
  setLink: () => Promise<void> | void;
  t: MudTranslate;
}

function noop() {}

export function buildBlockOptions(t: MudTranslate): {
  label: string;
  value: ToolbarBlock;
}[] {
  return [
    { label: t('ui.tiptap.toolbar.paragraph'), value: 'paragraph' },
    { label: t('ui.tiptap.toolbar.heading1'), value: 'heading-1' },
    { label: t('ui.tiptap.toolbar.heading2'), value: 'heading-2' },
    { label: t('ui.tiptap.toolbar.heading3'), value: 'heading-3' },
  ];
}

export function buildToolbarGroups(
  deps: ToolbarGroupDependencies,
): ToolbarItem[][] {
  const {
    getCurrentTextColor,
    insertImageByUrl,
    isMarkActive,
    isNodeActive,
    isTextAlignActive,
    runCommand,
    setLink,
    t,
  } = deps;

  return [
    [
      {
        action: () =>
          runCommand((target) => target.chain().focus().toggleBold().run()),
        icon: 'icon-[lucide--bold]',
        isActive: () => isMarkActive('bold'),
        key: 'bold',
        label: t('ui.tiptap.toolbar.bold'),
      },
      {
        action: () =>
          runCommand((target) => target.chain().focus().toggleItalic().run()),
        icon: 'icon-[lucide--italic]',
        isActive: () => isMarkActive('italic'),
        key: 'italic',
        label: t('ui.tiptap.toolbar.italic'),
      },
      {
        action: () =>
          runCommand((target) =>
            target.chain().focus().toggleUnderline().run(),
          ),
        icon: 'icon-[lucide--underline]',
        isActive: () => isMarkActive('underline'),
        key: 'underline',
        label: t('ui.tiptap.toolbar.underline'),
      },
      {
        action: () =>
          runCommand((target) => target.chain().focus().toggleStrike().run()),
        icon: 'icon-[lucide--strikethrough]',
        isActive: () => isMarkActive('strike'),
        key: 'strike',
        label: t('ui.tiptap.toolbar.strike'),
      },
      {
        action: () =>
          runCommand((target) => target.chain().focus().toggleCode().run()),
        icon: 'icon-[lucide--code]',
        isActive: () => isMarkActive('code'),
        key: 'code',
        label: t('ui.tiptap.toolbar.code'),
      },
      {
        action: () =>
          runCommand((target) =>
            target.chain().focus().toggleHighlight().run(),
          ),
        icon: 'icon-[lucide--highlighter]',
        isActive: () => isMarkActive('highlight'),
        key: 'highlight',
        label: t('ui.tiptap.toolbar.highlight'),
      },
      {
        action: noop,
        icon: 'icon-[lucide--paintbrush]',
        isActive: () => !!getCurrentTextColor(),
        key: 'textColor',
        label: t('ui.tiptap.toolbar.textColor'),
      },
    ],
    [
      {
        action: () =>
          runCommand((target) =>
            target.chain().focus().toggleBulletList().run(),
          ),
        icon: 'icon-[lucide--list]',
        isActive: () => isNodeActive('bulletList'),
        key: 'bulletList',
        label: t('ui.tiptap.toolbar.bulletList'),
      },
      {
        action: () =>
          runCommand((target) =>
            target.chain().focus().toggleOrderedList().run(),
          ),
        icon: 'icon-[lucide--list-ordered]',
        isActive: () => isNodeActive('orderedList'),
        key: 'orderedList',
        label: t('ui.tiptap.toolbar.orderedList'),
      },
      {
        action: () =>
          runCommand((target) =>
            target.chain().focus().toggleBlockquote().run(),
          ),
        icon: 'icon-[lucide--quote]',
        isActive: () => isNodeActive('blockquote'),
        key: 'blockquote',
        label: t('ui.tiptap.toolbar.blockquote'),
      },
      {
        action: () =>
          runCommand((target) =>
            target.chain().focus().toggleCodeBlock().run(),
          ),
        icon: 'icon-[lucide--square-code]',
        isActive: () => isNodeActive('codeBlock'),
        key: 'codeBlock',
        label: t('ui.tiptap.toolbar.codeBlock'),
      },
    ],
    [
      {
        action: () =>
          runCommand((target) =>
            target.chain().focus().setTextAlign('left').run(),
          ),
        icon: 'icon-[lucide--align-left]',
        isActive: () => isTextAlignActive('left'),
        key: 'alignLeft',
        label: t('ui.tiptap.toolbar.alignLeft'),
      },
      {
        action: () =>
          runCommand((target) =>
            target.chain().focus().setTextAlign('center').run(),
          ),
        icon: 'icon-[lucide--align-center]',
        isActive: () => isTextAlignActive('center'),
        key: 'alignCenter',
        label: t('ui.tiptap.toolbar.alignCenter'),
      },
      {
        action: () =>
          runCommand((target) =>
            target.chain().focus().setTextAlign('right').run(),
          ),
        icon: 'icon-[lucide--align-right]',
        isActive: () => isTextAlignActive('right'),
        key: 'alignRight',
        label: t('ui.tiptap.toolbar.alignRight'),
      },
    ],
    [
      {
        action: setLink,
        icon: 'icon-[lucide--link]',
        isActive: () => isMarkActive('link'),
        key: 'link',
        label: t('ui.tiptap.toolbar.link'),
      },
      {
        action: () => {
          runCommand((target) => {
            target.chain().focus().extendMarkRange('link').unsetLink().run();
          });
        },
        icon: 'icon-[lucide--unlink]',
        isActive: () => false,
        key: 'unlink',
        label: t('ui.tiptap.toolbar.unlink'),
      },
      {
        action: insertImageByUrl,
        icon: 'icon-[lucide--image-plus]',
        isActive: () => false,
        key: 'imageUrl',
        label: t('ui.tiptap.toolbar.imageUrl'),
      },
      {
        action: noop,
        icon: 'icon-[lucide--upload]',
        isActive: () => false,
        key: 'imageUpload',
        label: t('ui.tiptap.toolbar.imageUpload'),
      },
    ],
    [
      {
        action: () =>
          runCommand((target) => target.chain().focus().undo().run()),
        icon: 'icon-[lucide--undo-2]',
        isActive: () => false,
        key: 'undo',
        label: t('ui.tiptap.toolbar.undo'),
      },
      {
        action: () =>
          runCommand((target) => target.chain().focus().redo().run()),
        icon: 'icon-[lucide--redo-2]',
        isActive: () => false,
        key: 'redo',
        label: t('ui.tiptap.toolbar.redo'),
      },
      {
        action: () => {
          runCommand((target) => {
            target.chain().focus().unsetAllMarks().clearNodes().run();
          });
        },
        icon: 'icon-[lucide--eraser]',
        isActive: () => false,
        key: 'clear',
        label: t('ui.tiptap.toolbar.clearFormat'),
      },
    ],
  ];
}
