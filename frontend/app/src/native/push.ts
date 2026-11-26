import { PushNotifications } from '@capacitor/push-notifications';

import type { MobileApi } from '@/api/client';
import type { DeviceDescriptor } from '@/types/mobile';
import type { AppEventBus } from '@/utils/event-bus';

export interface NativePushOptions {
  api: MobileApi;
  device: DeviceDescriptor;
  eventBus: AppEventBus;
}

export async function registerNativePush(options: NativePushOptions) {
  let status = await PushNotifications.checkPermissions();
  if (status.receive !== 'granted') {
    status = await PushNotifications.requestPermissions();
  }
  if (status.receive !== 'granted') return () => undefined;

  await PushNotifications.register();
  const registration = await PushNotifications.addListener(
    'registration',
    (token) => {
      options.eventBus.emit('push:token', token.value);
      void options.api
        .registerDevice({ ...options.device, pushToken: token.value })
        .catch(() => undefined);
    },
  );
  const received = await PushNotifications.addListener(
    'pushNotificationReceived',
    () => {
      options.eventBus.emit('messages:changed', undefined);
      options.eventBus.emit('app:resume', undefined);
    },
  );
  const action = await PushNotifications.addListener(
    'pushNotificationActionPerformed',
    (event) => {
      const link = event.notification.data?.link;
      options.eventBus.emit(
        'push:action',
        typeof link === 'string' ? link : undefined,
      );
      options.eventBus.emit('messages:changed', undefined);
    },
  );

  return async () => {
    await Promise.all([
      registration.remove(),
      received.remove(),
      action.remove(),
    ]);
  };
}
