export type ToolbarBlock =
  'heading-1' | 'heading-2' | 'heading-3' | 'paragraph';

export type ToolbarMark =
  'bold' | 'code' | 'highlight' | 'italic' | 'link' | 'strike' | 'underline';

export type ToolbarNode =
  'blockquote' | 'bulletList' | 'codeBlock' | 'orderedList';

export type ToolbarTextAlign = '' | 'center' | 'left' | 'right';

export interface ToolbarItem {
  action: () => Promise<void> | void;
  icon: string;
  isActive: () => boolean;
  isDisabled?: () => boolean;
  key: string;
  label: string;
}
