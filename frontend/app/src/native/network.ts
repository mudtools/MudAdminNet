import { Network } from '@capacitor/network';

import type { NativeNetworkAdapter } from '@/composables/network';

export const nativeNetwork: NativeNetworkAdapter = {
  addListener: async (listener) => {
    const handle = await Network.addListener('networkStatusChange', listener);
    return () => handle.remove();
  },
  getStatus: async () => Network.getStatus(),
};
