import './iconify-offline/offline-icons';
import './svg/load';

export { GiteeIcon } from './iconify-offline';
export { createOfflineIconifyIcon } from './iconify-offline/create-offline-icon';
export { default as EmptyIcon } from './icons/empty-icon.vue';
export {
  SvgAntdvLogoIcon,
  SvgBellIcon,
  SvgCakeIcon,
  SvgCardIcon,
  SvgDownloadIcon,
  SvgMaxKeyIcon,
  SvgMessageUrl,
  SvgQQIcon,
  SvgTopiamIcon,
  SvgWechatIcon,
} from './svg';
/**
 * 使用antdv icon替换lucide-vue-next 只保留一个图标库
 */
export {
  ArrowDownOutlined as ArrowDown,
  ArrowLeftOutlined as ArrowLeft,
  VerticalRightOutlined as ArrowLeftToLine,
  SwapOutlined as ArrowRightLeft,
  VerticalLeftOutlined as ArrowRightToLine,
  ArrowUpOutlined as ArrowUp,
  BellOutlined as Bell,
  DownOutlined as ChevronDown,
  DoubleLeftOutlined as ChevronsLeft,
  DoubleRightOutlined as ChevronsRight,
  ExclamationCircleOutlined as CircleAlert,
  CheckCircleOutlined as CircleCheckBig,
  QuestionCircleOutlined as CircleHelp,
  CloseCircleOutlined as CircleX,
  EnterOutlined as CornerDownLeft,
  ExportOutlined as ExternalLink,
  ColumnWidthOutlined as FoldHorizontal,
  FullscreenOutlined as Fullscreen,
  HomeOutlined as Home,
  MenuOutlined as IconDefault,
  InfoCircleOutlined as Info,
  PicCenterOutlined as InspectionPanel,
  TranslationOutlined as Languages,
  AppstoreOutlined as LayoutGrid,
  LockOutlined as LockKeyhole,
  LogoutOutlined as LogOut,
  ReadOutlined as MailCheck,
  FullscreenOutlined as Maximize,
  FullscreenExitOutlined as Minimize,
  FullscreenExitOutlined as Minimize2,
  MoonOutlined as MoonStar,
  EllipsisOutlined as More,
  PicLeftOutlined as PanelLeft,
  PicRightOutlined as PanelRight,
  PushpinOutlined as Pin,
  PushpinFilled as PinOff,
  ReloadOutlined as RotateCw,
  SearchOutlined as Search,
  SearchOutlined as SearchX,
  SettingOutlined as Settings,
  SunOutlined as Sun,
  DesktopOutlined as SunMoon,
  CloseOutlined as X,
} from '@antdv-next/icons';
export type { IconifyIcon as IconifyIconStructure } from '@iconify/vue/offline';
/**
 * 统一使用 offline 版 Icon：图标全部来自本地 offline-icons.ts 与本地 SVG，
 * 组件在图标缺失时只渲染空内容，不会向 api.iconify.design 发起请求（内网/离线部署必需）。
 * 注意：offline 版与在线版各有独立图标存储，addIcon 也必须从同一入口导入。
 */
export {
  addCollection,
  addIcon,
  Icon as IconifyIcon,
} from '@iconify/vue/offline';
export { VbenIcon } from '@mud/ui/adapter';
