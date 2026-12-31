import { onScopeDispose, ref } from 'vue';

/** 响应式媒体查询：替代 @vueuse/core，仅依赖浏览器 matchMedia 并在作用域销毁时解绑。 */
export function useMediaQuery(query: string) {
  const matches = ref(false);
  if (typeof window === 'undefined' || !window.matchMedia) {
    return matches;
  }
  const media = window.matchMedia(query);
  matches.value = media.matches;
  const onChange = (event: MediaQueryListEvent) => {
    matches.value = event.matches;
  };
  media.addEventListener('change', onChange);
  onScopeDispose(() => {
    media.removeEventListener('change', onChange);
  });
  return matches;
}
