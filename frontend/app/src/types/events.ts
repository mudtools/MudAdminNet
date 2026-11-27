import type { SSEMessage } from '@mud/contracts';

export interface AppEvents {
  'app:resume': undefined;
  'message:received': SSEMessage;
  'messages:changed': undefined;
  'network:change': boolean;
  'push:action': string | undefined;
  'push:retry': undefined;
  'push:token': string;
  'session:changed': boolean;
}

export type AppEventName = keyof AppEvents;

export type AppEventListener<TName extends AppEventName> = (
  payload: AppEvents[TName],
) => void;
