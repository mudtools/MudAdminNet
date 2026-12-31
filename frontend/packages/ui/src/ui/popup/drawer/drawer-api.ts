import type { DrawerApiOptions, DrawerState } from './drawer';

import { PopupApiBase } from '../popup-api';

const DEFAULT_DRAWER_STATE: DrawerState = {
  class: '',
  closable: true,
  closeIconPlacement: 'right',
  closeOnClickModal: true,
  closeOnPressEscape: true,
  confirmLoading: false,
  contentClass: '',
  footer: true,
  header: true,
  isOpen: false,
  loading: false,
  modal: true,
  openAutoFocus: false,
  placement: 'right',
  showCancelButton: true,
  showConfirmButton: true,
  submitting: false,
  title: '',
};

export class DrawerApi extends PopupApiBase<DrawerState, DrawerApiOptions> {
  constructor(options: DrawerApiOptions = {}) {
    super(options, DEFAULT_DRAWER_STATE);
  }

  /**
   * loading和lock的区别
   * loading允许关闭窗口
   * lock不允许关闭窗口
   * @param loading 是否loading
   */
  drawerLoading(loading: boolean) {
    this.setState({ confirmDisabled: loading, loading });
  }
}
