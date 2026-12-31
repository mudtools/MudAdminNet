import type { ModalApiOptions, ModalState } from './modal';

import { PopupApiBase } from '../popup-api';

const DEFAULT_MODAL_STATE: ModalState = {
  bordered: true,
  centered: false,
  class: '',
  closeOnClickModal: true,
  closeOnPressEscape: true,
  confirmDisabled: false,
  confirmLoading: false,
  contentClass: '',
  destroyOnClose: true,
  draggable: true,
  overflow: false,
  footer: true,
  footerClass: '',
  fullscreen: false,
  fullscreenButton: true,
  header: true,
  headerClass: '',
  isOpen: false,
  loading: false,
  modal: true,
  openAutoFocus: false,
  showCancelButton: true,
  showConfirmButton: true,
  title: '',
  animationType: 'slide',
};

export class ModalApi extends PopupApiBase<ModalState, ModalApiOptions> {
  constructor(options: ModalApiOptions = {}) {
    super(options, DEFAULT_MODAL_STATE);
  }

  /**
   * loading和lock的区别
   * loading允许关闭窗口
   * lock不允许关闭窗口
   * @param loading 是否loading
   */
  modalLoading(loading: boolean) {
    this.setState({ confirmDisabled: loading, loading });
  }
}
