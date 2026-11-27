import type {
  FieldAutosizeConfig,
  FieldClearTrigger,
  FieldEnterKeyHint,
  FieldFormatTrigger,
  FieldTextAlign,
  FieldType,
  FieldValidateTrigger,
  FieldRule as VanFieldRule,
} from 'vant/es/field';
import type { ListDirection, ListInstance } from 'vant/es/list';
import type {
  Numeric as PickerNumeric,
  Interceptor as VanInterceptor,
} from 'vant/es/utils';

import type { CSSProperties, HTMLAttributes, TeleportProps } from 'vue';

export interface MobilePageProps {
  /** 导航栏由页面自行渲染，避免嵌套重复占位。 */
  navbar?: boolean;
  /** 页面内容是否可滚动。 */
  scrollable?: boolean;
  /** 是否预留底部标签栏高度。 */
  tabbar?: boolean;
  /** 是否预留底部动作条高度。 */
  actionbar?: boolean;
  /** 顶部安全区是否由外层状态栏处理，默认 true。 */
  safeAreaInsetTop?: boolean;
}

export interface MobileNavBarProps {
  title?: string;
  leftText?: string;
  rightText?: string;
  leftArrow?: boolean;
  fixed?: boolean;
  border?: boolean;
  zIndex?: number | string;
  placeholder?: boolean;
  safeAreaInsetTop?: boolean;
  leftDisabled?: boolean;
  rightDisabled?: boolean;
  /** 默认返回上一页；传 false 可完全接管左键行为。 */
  backable?: boolean;
}

export type MobileTabbarItem = {
  /** 选中图标，未传时使用 icon。 */
  activeIcon?: string;
  badge?: number | string;
  disabled?: boolean;
  dot?: boolean;
  icon?: string;
  /** 可读标题，也用作无图标时的显示文本。 */
  label: string;
  /** 必填，作为 v-model 与路由匹配值。 */
  name: number | string;
  replace?: boolean;
  /** hash 路由地址。 */
  to?: string;
  url?: string;
};

export interface MobileTabbarProps {
  modelValue: number | string;
  items: MobileTabbarItem[];
  route?: boolean;
  fixed?: boolean;
  border?: boolean;
  zIndex?: number | string;
  placeholder?: boolean;
  activeColor?: string;
  inactiveColor?: string;
  safeAreaInsetBottom?: boolean | null;
  beforeChange?: (active: number | string) => boolean | Promise<boolean>;
}

export interface MobileListProps {
  loading?: boolean;
  finished?: boolean;
  error?: boolean;
  disabled?: boolean;
  offset?: number | string;
  errorText?: string;
  loadingText?: null | string;
  finishedText?: string;
  direction?: ListDirection;
  immediateCheck?: boolean;
  /** 滚动容器；默认使用页面内容容器。 */
  scroller?: Element | null | string;
  onLoad?: () => void;
  'onUpdate:loading'?: (loading: boolean) => void;
  'onUpdate:error'?: (error: boolean) => void;
}

export type MobileListInstance = Pick<ListInstance, 'check'>;

export interface MobilePullRefreshProps {
  modelValue?: boolean;
  disabled?: boolean;
  headHeight?: number | string;
  successText?: string;
  pullingText?: string;
  loosingText?: string;
  loadingText?: string;
  pullDistance?: number | string;
  successDuration?: number | string;
  animationDuration?: number | string;
  onRefresh?: () => Promise<void> | void;
  'onUpdate:modelValue'?: (refreshing: boolean) => void;
}

export interface MobileFormProps {
  colon?: boolean;
  disabled?: boolean;
  readonly?: boolean;
  required?: 'auto' | boolean;
  showError?: boolean;
  labelWidth?: number | string;
  labelAlign?: 'center' | 'left' | 'right' | 'top';
  inputAlign?: 'center' | 'left' | 'right';
  scrollToError?: boolean;
  scrollToErrorPosition?: ScrollLogicalPosition;
  validateFirst?: boolean;
  submitOnEnter?: boolean;
  showErrorMessage?: boolean;
  errorMessageAlign?: 'center' | 'left' | 'right';
  validateTrigger?: MobileFieldValidateTrigger | MobileFieldValidateTrigger[];
  onSubmit?: () => void;
  onFailed?: () => void;
}

export type MobileFieldValidateTrigger = FieldValidateTrigger;
export type MobileFieldType = FieldType;
export type MobileFieldRule = VanFieldRule;
export type MobileFieldAutosizeConfig = FieldAutosizeConfig;
export type MobileFieldClearTrigger = FieldClearTrigger;
export type MobileFieldFormatTrigger = FieldFormatTrigger;
export type MobileFieldTextAlign = FieldTextAlign;
export type MobileFieldEnterKeyHint = FieldEnterKeyHint;

export interface MobileFieldProps {
  id?: string;
  name?: string;
  modelValue: number | string;
  label?: string;
  title?: string;
  placeholder?: string;
  type?: MobileFieldType;
  rows?: number | string;
  required?: 'auto' | boolean;
  rules?: MobileFieldRule[];
  disabled?: boolean;
  readonly?: boolean;
  clearable?: boolean;
  maxlength?: number | string;
  min?: number;
  max?: number;
  autosize?: boolean | MobileFieldAutosizeConfig;
  showWordLimit?: boolean;
  leftIcon?: string;
  rightIcon?: string;
  icon?: string;
  iconPrefix?: string;
  border?: boolean;
  center?: boolean;
  isLink?: boolean;
  clickable?: boolean | null;
  labelWidth?: number | string;
  labelAlign?: 'center' | 'left' | 'right' | 'top';
  inputAlign?: 'center' | 'left' | 'right';
  colon?: boolean;
  error?: boolean;
  errorMessage?: string;
  errorMessageAlign?: MobileFieldTextAlign;
  autofocus?: boolean;
  inputmode?: HTMLAttributes['inputmode'];
  enterkeyhint?: MobileFieldEnterKeyHint;
  autocomplete?: string;
  autocapitalize?: string;
  autocorrect?: string;
  spellcheck?: boolean;
  clearTrigger?: MobileFieldClearTrigger;
  formatTrigger?: MobileFieldFormatTrigger;
  formatter?: (value: string) => string;
  arrowDirection?: 'down' | 'left' | 'right' | 'up';
  valueClass?: unknown;
  labelClass?: unknown;
  titleClass?: unknown;
  titleStyle?: CSSProperties | string;
  'onUpdate:modelValue'?: (value: number | string) => void;
  onFocus?: () => void;
  onBlur?: () => void;
  onClear?: () => void;
  onClickInput?: () => void;
  onClickLeftIcon?: () => void;
  onClickRightIcon?: () => void;
}

export interface MobilePickerOption {
  text: number | string;
  value: number | string;
  disabled?: boolean;
  children?: MobilePickerOption[];
  className?: unknown;
  [key: string]: unknown;
}

export type MobilePickerColumns = MobilePickerOption[];
export type MobilePickerValue = PickerNumeric[];
export type MobilePickerColumn = MobilePickerOption[];

export interface MobilePickerProps {
  modelValue?: MobilePickerValue;
  columns: MobilePickerColumns;
  title?: string;
  loading?: boolean;
  readonly?: boolean;
  allowHtml?: boolean;
  columnsFieldNames?: MobilePickerFieldNames;
  showToolbar?: boolean;
  toolbarPosition?: 'bottom' | 'top';
  cancelButtonText?: string;
  confirmButtonText?: string;
  optionHeight?: number | string;
  visibleOptionNum?: number | string;
  swipeDuration?: number | string;
  'onUpdate:modelValue'?: (value: MobilePickerValue) => void;
  onConfirm?: MobilePickerEvent;
  onChange?: MobilePickerChangeEvent;
  onCancel?: MobilePickerEvent;
}

export interface MobilePickerFieldNames {
  text?: string;
  value?: string;
  children?: string;
}

export type MobilePickerSelectedOptions = Array<MobilePickerOption | undefined>;

export interface MobilePickerSelection {
  selectedValues: MobilePickerValue;
  selectedOptions: MobilePickerSelectedOptions;
  selectedIndexes: number[];
}

export type MobilePickerEvent = (selection: MobilePickerSelection) => void;
export type MobilePickerChangeEvent = (
  selection: MobilePickerSelection & { columnIndex: number },
) => void;

export interface MobilePopupProps {
  modelValue: boolean;
  position?: MobilePopupPosition;
  round?: boolean;
  closeable?: boolean;
  closeIcon?: string;
  closeIconPosition?: 'bottom-left' | 'bottom-right' | 'top-left' | 'top-right';
  title?: string;
  zIndex?: number | string;
  overlay?: boolean;
  duration?: number | string;
  teleport?: TeleportProps['to'];
  lockScroll?: boolean;
  lazyRender?: boolean;
  destroyOnClose?: boolean;
  safeAreaInsetTop?: boolean;
  safeAreaInsetBottom?: boolean;
  closeOnClickOverlay?: boolean;
  closeOnPopstate?: boolean;
  overlayStyle?: CSSProperties;
  'onUpdate:modelValue'?: (visible: boolean) => void;
  onOpen?: () => void;
  onOpened?: () => void;
  onClose?: () => void;
  onClosed?: () => void;
  onClickOverlay?: () => void;
  onClickCloseIcon?: () => void;
}

export type MobilePopupPosition =
  'bottom' | 'center' | 'left' | 'right' | 'top';

export interface MobileActionSheetAction {
  name: string;
  color?: string;
  icon?: string;
  subname?: string;
  loading?: boolean;
  disabled?: boolean;
  className?: unknown;
}

export interface MobileActionSheetProps {
  modelValue: boolean;
  actions: MobileActionSheetAction[];
  title?: string;
  description?: string;
  cancelText?: string;
  closeable?: boolean;
  closeIcon?: string;
  round?: boolean;
  zIndex?: number | string;
  overlay?: boolean;
  duration?: number | string;
  teleport?: TeleportProps['to'];
  lockScroll?: boolean;
  lazyRender?: boolean;
  closeOnClickOverlay?: boolean;
  closeOnClickAction?: boolean;
  closeOnPopstate?: boolean;
  safeAreaInsetBottom?: boolean;
  overlayStyle?: CSSProperties;
  'onUpdate:modelValue'?: (visible: boolean) => void;
  onSelect?: (action: MobileActionSheetAction, index: number) => void;
  onCancel?: () => void;
  onOpen?: () => void;
  onOpened?: () => void;
  onClose?: () => void;
  onClosed?: () => void;
}

export interface MobileUploaderProps {
  modelValue: MobileUploaderFile[];
  /** 仅由应用适配器消费，组件本身不发送网络请求。 */
  uploadUrl?: string;
  /** 仅由应用适配器消费，需返回 Vant UploaderFileListItem。 */
  customUpload?: (
    file: File,
  ) => MobileUploaderFile | Promise<MobileUploaderFile>;
  name?: number | string;
  accept?: string;
  capture?: string;
  multiple?: boolean;
  disabled?: boolean;
  readonly?: boolean;
  lazyLoad?: boolean;
  maxCount?: number | string;
  maxSize?: MobileUploaderMaxSize;
  resultType?: 'dataUrl' | 'file' | 'text';
  imageFit?: CSSProperties['objectFit'];
  uploadIcon?: string;
  uploadText?: string;
  deletable?: boolean;
  reupload?: boolean;
  showUpload?: boolean;
  previewSize?: [number | string, number | string] | number | string;
  previewImage?: boolean;
  previewFullImage?: boolean;
  beforeRead?: MobileUploaderBeforeRead;
  afterRead?: MobileUploaderAfterRead;
  beforeDelete?: MobileUploaderInterceptor;
  'onUpdate:modelValue'?: (files: MobileUploaderFile[]) => void;
  onDelete?: (
    file: MobileUploaderFile,
    detail: { index: number; name: number | string },
  ) => void;
  onOversize?: (file: File) => void;
  onClickUpload?: () => void;
  onClickPreview?: (file: MobileUploaderFile) => void;
  onClickReupload?: (file: MobileUploaderFile) => void;
  onClosePreview?: () => void;
  onUploadSuccess?: (file: MobileUploaderFile) => void;
  onUploadError?: (error: unknown, file: File) => void;
}

export type MobileUploaderMaxSize = ((file: File) => boolean) | number | string;

export interface MobileUploaderFile {
  url?: string;
  file?: File;
  objectUrl?: string;
  content?: string;
  isImage?: boolean;
  status?: '' | 'done' | 'failed' | 'uploading';
  message?: string;
  imageFit?: CSSProperties['objectFit'];
  deletable?: boolean;
  reupload?: boolean;
  previewSize?: number | string;
  beforeDelete?: MobileUploaderInterceptor;
  [key: string]: unknown;
}

export type MobileUploaderBeforeRead = (
  file: File | File[],
  detail: { index: number; name: number | string },
) => boolean | Promise<File | File[] | undefined> | undefined;

export type MobileUploaderAfterRead = (
  item: MobileUploaderFile | MobileUploaderFile[],
  detail: { index: number; name: number | string },
) => void;

export type MobileUploaderInterceptor = VanInterceptor;

export interface MobileDialogProps {
  modelValue: boolean;
  title?: string;
  message?: string;
  width?: number | string;
  theme?: 'default' | 'round-button';
  messageAlign?: 'center' | 'justify' | 'left' | 'right';
  zIndex?: number | string;
  overlay?: boolean;
  duration?: number | string;
  teleport?: TeleportProps['to'];
  lockScroll?: boolean;
  lazyRender?: boolean;
  destroyOnClose?: boolean;
  closeOnPopstate?: boolean;
  closeOnClickOverlay?: boolean;
  showCancelButton?: boolean;
  cancelButtonText?: string;
  cancelButtonColor?: string;
  cancelButtonDisabled?: boolean;
  showConfirmButton?: boolean;
  confirmButtonText?: string;
  confirmButtonColor?: string;
  confirmButtonDisabled?: boolean;
  overlayStyle?: CSSProperties;
  /** 返回 false 或拒绝 Promise 可阻止关闭。 */
  beforeClose?: MobileDialogInterceptor;
  'onUpdate:modelValue'?: (visible: boolean) => void;
  onConfirm?: () => Promise<void> | void;
  onCancel?: () => Promise<void> | void;
}

export type MobileDialogInterceptor = VanInterceptor;

export interface MobileConfirmDialogOptions extends Omit<
  MobileDialogProps,
  'beforeClose' | 'modelValue' | 'onCancel' | 'onConfirm'
> {
  message: string;
  onConfirm?: () => Promise<void> | void;
  onCancel?: () => Promise<void> | void;
  beforeClose?: MobileDialogInterceptor;
}

export interface MobileToastProps {
  modelValue: boolean;
  message: number | string;
  type?: 'fail' | 'loading' | 'success' | 'text';
  icon?: string;
  iconSize?: number | string;
  duration?: number;
  position?: 'bottom' | 'middle' | 'top';
  teleport?: TeleportProps['to'];
  wordBreak?: 'break-all' | 'break-word' | 'normal';
  loadingType?: 'circular' | 'spinner';
  forbidClick?: boolean;
  closeOnClick?: boolean;
  closeOnClickOverlay?: boolean;
  overlay?: boolean;
  overlayClass?: unknown;
  overlayStyle?: CSSProperties;
  zIndex?: number | string;
  className?: unknown;
  transition?: string;
  iconPrefix?: string;
  onClose?: () => void;
  'onUpdate:modelValue'?: (visible: boolean) => void;
}

export type MobileToastVariant = NonNullable<MobileToastProps['type']>;
export type MobileToastType = Exclude<MobileToastVariant, 'text'>;

export interface MobileToastOptions extends Omit<
  MobileToastProps,
  'message' | 'modelValue' | 'onClose' | 'onUpdate:modelValue'
> {
  message: number | string;
  type?: MobileToastVariant;
  onClose?: () => void;
}

export interface MobileToastHandle {
  close: () => void;
}

export interface MobileActionBarAction {
  /** 必填且应稳定唯一，用于区分并发加载和事件归属。 */
  key: string;
  text: string;
  icon?: string;
  color?: string;
  type?: 'danger' | 'default' | 'primary' | 'success' | 'warning';
  disabled?: boolean;
  loading?: boolean;
  /** 异步点击统一加载直到 settle，防止重复办理。 */
  onClick?: () => Promise<void> | void;
  /** 兼容 Vant 的 hash/url 跳转；与 onClick 同时存在时仅执行 onClick。 */
  to?: string;
  url?: string;
  replace?: boolean;
}

export interface MobileActionBarProps {
  actions?: MobileActionBarAction[];
  placeholder?: boolean;
  safeAreaInsetBottom?: boolean;
  zIndex?: number | string;
  onAction?: (action: MobileActionBarAction, index: number) => void;
  onActionError?: (error: unknown, action: MobileActionBarAction) => void;
}

export interface MobileSafeAreaInsets {
  top: number;
  right: number;
  bottom: number;
  left: number;
}

export interface MobileDeviceInfo {
  platform: 'android' | 'h5' | 'ios' | 'unknown';
  isNative: boolean;
  isIos: boolean;
  isAndroid: boolean;
  isStandalone: boolean;
  pixelRatio: number;
  viewportWidth: number;
  viewportHeight: number;
  screenWidth: number;
  screenHeight: number;
  safeAreaInsets: MobileSafeAreaInsets;
}

export interface NativeDeviceInfo {
  platform: 'android' | 'ios' | 'unknown' | 'web';
  operatingSystem?: string;
  model?: string;
  androidSDKVersion?: number;
  iOSVersion?: string;
  webViewVersion?: string;
}

export interface UseMobileDeviceOptions {
  /** 未匹配到 Capacitor 桥时是否返回 isNative=false，默认 true。 */
  fallbackToWeb?: boolean;
  /** 是否监听 viewport 变化，默认 true。 */
  watchViewport?: boolean;
}
