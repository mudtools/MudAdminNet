/**
 * APP 的 Vant 适配出口。
 *
 * @mud/mobile-ui 当前只声明了空出口，尚未提供可复用组件。此处仅转发 Vant
 * 官方组件，不复制 mobile-ui 实现；共享包补齐后，将页面导入替换为对应出口。
 */
export {
  Button,
  Cell,
  CellGroup,
  Checkbox,
  Dialog,
  Empty,
  Field,
  Form,
  Icon,
  List,
  Loading,
  NavBar,
  Popup,
  PullRefresh,
  Sticky,
  Tabbar,
  TabbarItem,
  Tabs,
  Tag,
  Toast,
  Uploader,
} from 'vant';
