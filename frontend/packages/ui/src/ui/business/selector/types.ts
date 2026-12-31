import type {
  SelectorItem,
  SelectorMode,
  SelectorSource,
} from '@mud/selectors';

/** 候选表格的列声明：只描述“取哪个字段 + 标题”，渲染交给调用方插槽。 */
export interface SelectorColumn {
  /** `label` / `description` / `status` 有默认渲染，其它 key 需提供 `cell-${key}` 插槽 */
  key: string;
  title: string;
  width?: number;
}

export interface SelectorStatusOption {
  label: string;
  value: string;
}

/**
 * 可覆盖的文案。
 *
 * 通用组件不假设调用方的业务命名空间，因此默认取 `pages.components.selector.*`，
 * 调用方（如知识库导入）可通过该对象替换标题类文案。
 */
export interface SelectorLabels {
  keywordPlaceholder?: string;
  search?: string;
  reset?: string;
  selected?: string;
  empty?: string;
  clear?: string;
  remove?: string;
  groupAll?: string;
  groupLoadFailed?: string;
  limit?: string;
  unresolved?: string;
  loadFailed?: string;
  retry?: string;
  selectRequired?: string;
  confirm?: string;
  cancel?: string;
  /** 下面几项是纯展示文案，调用方一般不改，留出覆盖口只是为了特殊场景 */
  allStatus?: string;
  group?: string;
  itemColumn?: string;
  noSelected?: string;
  /** 单选弹窗标题 */
  title?: string;
  /** 多选弹窗标题（与单选区分，避免“选择一个”与多选语义矛盾） */
  multiTitle?: string;
  /** 触发器占位提示 */
  placeholder?: string;
  total?: string;
  unavailable?: string;
  /** 多选输入框里“已选 N 项”的提示 */
  selectedCount?: string;
  /** 数据源不可用（无权限）时退化为纯 ID 输入的占位提示 */
  rawPlaceholder?: string;
}

/** 弹窗与字段共用的数据源相关属性。 */
export interface SelectorBaseProps {
  source: SelectorSource;
  mode?: SelectorMode;
  maxSelect?: number;
  allowKeys?: string[];
  excludeKeys?: string[];
  defaultStatus?: string;
  labels?: SelectorLabels;
  statusOptions?: SelectorStatusOption[];
  columns?: SelectorColumn[];
}

/** 选择弹窗的全部 props：在基础数据源属性上补充弹窗开关与提交流程。 */
export interface SelectorDialogProps extends SelectorBaseProps {
  /** 提交前确认；返回 false 中止（如未发布内容二次确认） */
  beforeSubmit?: (items: SelectorItem[]) => boolean | Promise<boolean>;
  /** 分组树的打开项；为空表示全部 */
  defaultGroupId?: string;
  initialKeys?: string[];
  okText?: string;
  open: boolean;
  /** 仅渲染用的状态文案（不生成筛选项，用于客户端合成状态，如导入态） */
  statusLabels?: Record<string, string>;
  /** 自定义提交动作；返回 false 时保持弹窗打开（如批量导入失败） */
  submitHandler?: (
    items: SelectorItem[],
  ) => boolean | Promise<boolean | void> | void;
  title?: string;
}

export interface SelectorDialogEmits {
  finish: [items: SelectorItem[], keys: string[]];
  'update:open': [open: boolean];
}

/** 选择弹窗向视图回传的事件出口：降级、完成提交与开关同步。 */
export interface SelectorDialogEmitter {
  degrade: () => void;
  finish: (items: SelectorItem[], keys: string[]) => void;
  updateOpen: (open: boolean) => void;
}
