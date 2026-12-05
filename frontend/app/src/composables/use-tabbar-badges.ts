import { onMounted, onUnmounted, reactive } from 'vue';

import {
  useAppEventBus,
  useMobileApi,
  useNetwork,
  useSession,
} from '@/utils/inject';

/**
 * Tabbar 角标：待办数与未读消息数。
 *
 * 只在已登录且在线时拉取；消息/网络/前台恢复/会话变化时重算，避免各页面各自重复请求。
 */
export function useTabbarBadges() {
  const api = useMobileApi();
  const events = useAppEventBus();
  const network = useNetwork();
  const session = useSession();
  const badges = reactive({ pending: 0, unread: 0 });
  let disposed = false;

  async function refresh() {
    if (disposed || !session.authenticated || !network.online) return;
    const [messages, tasks] = await Promise.allSettled([
      api.unreadMessages(),
      api.tasks('wait', { pageNum: 1, pageSize: 1 }),
    ]);
    if (disposed) return;
    if (messages.status === 'fulfilled') badges.unread = messages.value;
    if (tasks.status === 'fulfilled') badges.pending = tasks.value.total;
  }

  const removers = [
    events.on('messages:changed', () => void refresh()),
    events.on('message:received', () => void refresh()),
    events.on('network:change', (online) => {
      if (online) void refresh();
    }),
    events.on('app:resume', () => void refresh()),
    events.on('session:changed', (enabled) => {
      if (enabled) {
        void refresh();
        return;
      }
      badges.pending = 0;
      badges.unread = 0;
    }),
  ];

  onMounted(() => void refresh());
  onUnmounted(() => {
    disposed = true;
    removers.forEach((remove) => remove());
  });

  return { badges, refresh };
}
