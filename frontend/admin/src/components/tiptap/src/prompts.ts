import { h, ref } from 'vue';

import { Input } from 'antdv-next';

export interface PromptStringOptions {
  content?: string;
  defaultValue?: string;
  title: string;
}

/**
 * 基于 window.modal.confirm 的输入型 prompt
 * 取消返回 undefined，确认返回输入值
 */
export function promptString(
  options: PromptStringOptions,
): Promise<string | undefined> {
  const value = ref(options.defaultValue ?? '');
  const resolver = {
    resolve: (_: string | undefined) => {},
  };
  let done = false;

  const finish = (
    result: string | undefined,
    instance: { destroy: () => void },
  ) => {
    if (done) {
      return;
    }
    done = true;
    instance.destroy();
    resolver.resolve(result);
  };

  const promise = new Promise<string | undefined>((r) => {
    resolver.resolve = r;
  });

  const instance = window.modal.confirm({
    autoFocusButton: null,
    content: () =>
      h(Input, {
        autofocus: true,
        placeholder: options.content,
        value: value.value,
        'onUpdate:value': (v: string) => {
          value.value = v;
        },
        onPressEnter: () => finish(value.value, instance),
      }),
    onCancel: () => finish(undefined, instance),
    onOk: () => finish(value.value, instance),
    title: options.title,
  });

  return promise;
}
