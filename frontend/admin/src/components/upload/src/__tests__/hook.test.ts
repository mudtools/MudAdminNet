import type { UploadChangeParam, UploadFile } from 'antdv-next';

import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h, ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useUpload } from '../hook';

const ossMocks = vi.hoisted(() => ({
  ossInfo: vi.fn(),
}));

vi.mock('@/api/system/oss', () => ({
  ossInfo: ossMocks.ossInfo,
}));

vi.mock('@/locales', () => ({
  $t: (key: string) => key,
}));

vi.mock('antdv-next', () => ({
  Upload: { LIST_IGNORE: 'LIST_IGNORE' },
}));

/** 构造一页 OSS 文件信息 */
function ossFile(ossId: string) {
  return {
    fileName: `file-${ossId}.pdf`,
    ossId,
    url: `https://cdn.example.com/${ossId}.pdf`,
  };
}

function mountUpload(props: Record<string, unknown> = {}) {
  let api: any;
  const Host = defineComponent({
    name: 'UploadHost',
    props: {
      abortOnUnmounted: { default: true, type: Boolean },
      api: { default: undefined, type: Function },
      keepMissingId: { default: false, type: Boolean },
      maxCount: { default: 1, type: Number },
      maxSize: { default: 5, type: Number },
      removeOnError: { default: true, type: Boolean },
      removeConfirm: { default: false, type: Boolean },
      showSuccessMsg: { default: false, type: Boolean },
    },
    emits: ['change', 'remove', 'success'],
    setup(innerProps, { emit, expose }) {
      const value = ref('');
      const upload = useUpload(
        innerProps as any,
        emit as any,
        value as any,
        'file',
      );
      api = upload;
      expose({
        ...upload,
        setValue: (next: string) => {
          value.value = next;
        },
        value,
      });
      return () => h('div');
    },
  });
  const wrapper = mount(Host, { props });
  return { api, wrapper };
}

beforeEach(() => {
  vi.clearAllMocks();
  (window as any).message = {
    error: vi.fn(),
    success: vi.fn(),
  };
});

describe('useUpload', () => {
  it('beforeUpload 边界：等于上限允许，超过上限拒绝并提示', () => {
    const { api } = mountUpload({ maxSize: 1 });
    const equalFile = new File([new Uint8Array(1024 * 1024)], 'a.pdf');
    const tooBigFile = new File([new Uint8Array(1024 * 1024 + 1)], 'b.pdf');

    expect(api.beforeUpload(equalFile)).toBe(equalFile);
    expect(api.beforeUpload(tooBigFile)).toBe('LIST_IGNORE');
    expect((window as any).message.error).toHaveBeenCalledTimes(1);
  });

  it('外部赋值竞态：旧响应不得覆盖新的回显列表', async () => {
    const resolvers: Array<(rows: unknown[]) => void> = [];
    ossMocks.ossInfo.mockImplementation(
      () =>
        new Promise((resolve) => {
          resolvers.push(resolve);
        }),
    );
    const { wrapper } = mountUpload();
    const vm = wrapper.vm as any;

    vm.setValue('1');
    await flushPromises();
    vm.setValue('2');
    await flushPromises();
    expect(ossMocks.ossInfo).toHaveBeenCalledTimes(2);

    // 后发请求先返回
    resolvers[1]?.([ossFile('2')]);
    await flushPromises();
    expect(vm.innerFileList.map((item: UploadFile) => item.uid)).toEqual(['2']);

    // 旧请求迟到不得覆盖
    resolvers[0]?.([ossFile('1')]);
    await flushPromises();
    expect(vm.innerFileList.map((item: UploadFile) => item.uid)).toEqual(['2']);
  });

  it('清空绑定值时丢弃在途响应并清空列表', async () => {
    let resolveFirst: ((rows: unknown[]) => void) | undefined;
    ossMocks.ossInfo.mockImplementation(
      () =>
        new Promise((resolve) => {
          resolveFirst = resolve;
        }),
    );
    const { wrapper } = mountUpload();
    const vm = wrapper.vm as any;
    vm.setValue('1');
    await flushPromises();
    vm.setValue('');
    resolveFirst?.([ossFile('1')]);
    await flushPromises();
    expect(vm.innerFileList).toEqual([]);
  });

  it('多文件移除按 uid 精确删除 id 并抛出 remove 事件', async () => {
    ossMocks.ossInfo.mockResolvedValue([ossFile('1'), ossFile('2')]);
    const { wrapper } = mountUpload({ maxCount: 2 });
    const vm = wrapper.vm as any;
    vm.setValue('1,2');
    await flushPromises();

    vm.handleRemove({ name: 'a.pdf', uid: '1' } as UploadFile);
    expect(vm.value).toBe('2');
    expect(wrapper.emitted('remove')).toHaveLength(1);
  });

  it('错误文件不在列表中时标记失败而非误删最后一个', async () => {
    const { api } = mountUpload();
    const fileList = [
      ossFile('1') as unknown as UploadFile,
      ossFile('2') as unknown as UploadFile,
    ];
    const orphan = { name: 'x.pdf', status: 'error' } as UploadFile;
    api.handleChange({
      file: orphan,
      fileList,
    } as UploadChangeParam);
    expect(fileList).toHaveLength(2);
    expect(orphan.status).toBe('error');
  });

  it('上传失败回调 onError，请求层已提示的异常不重复弹窗', async () => {
    const consoleError = vi
      .spyOn(console, 'error')
      .mockImplementation(() => undefined);
    const makeTask = (error: Error) => ({
      abort: vi.fn(),
      onUpload: vi.fn(),
      then: (onFulfilled: any, onRejected: any) =>
        Promise.reject(error).then(onFulfilled, onRejected),
    });

    const plainOnError = vi.fn();
    const plain = mountUpload({
      api: vi.fn(() => makeTask(new Error('network'))),
    });
    await plain.api.customRequest({
      file: new File(['x'], 'a.pdf'),
      onError: plainOnError,
      onProgress: vi.fn(),
      onSuccess: vi.fn(),
    });
    expect(plainOnError).toHaveBeenCalledTimes(1);
    expect((window as any).message.error).toHaveBeenCalledTimes(1);

    (window as any).message.error.mockClear();
    const httpOnError = vi.fn();
    const http = mountUpload({
      api: vi.fn(() =>
        makeTask(
          Object.assign(new Error('server rejected'), { isAxiosError: true }),
        ),
      ),
    });
    await http.api.customRequest({
      file: new File(['x'], 'a.pdf'),
      onError: httpOnError,
      onProgress: vi.fn(),
      onSuccess: vi.fn(),
    });
    expect(httpOnError).toHaveBeenCalledTimes(1);
    expect((window as any).message.error).not.toHaveBeenCalled();
    consoleError.mockRestore();
  });

  it('上传成功写回绑定值后，不误跳过下一次外部赋值的水合', async () => {
    ossMocks.ossInfo.mockResolvedValue([ossFile('8')]);
    const { wrapper } = mountUpload();
    const vm = wrapper.vm as any;
    const uploadedFile = {
      name: 'a.pdf',
      response: {
        fileName: 'a.pdf',
        ossId: '9',
        url: 'https://cdn.example.com/9.pdf',
      },
      status: 'done',
      uid: 'upload-1',
    } as UploadFile;

    apiCallHandleChange(vm, uploadedFile);
    await flushPromises();
    expect(vm.value).toBe('9');
    // 上传完成写回不应触发 ossInfo 查询
    expect(ossMocks.ossInfo).not.toHaveBeenCalled();

    vm.setValue('8');
    await flushPromises();
    expect(ossMocks.ossInfo).toHaveBeenCalledWith(['8']);
    expect(vm.innerFileList.map((item: UploadFile) => item.uid)).toEqual(['8']);
  });
});

function apiCallHandleChange(vm: any, file: UploadFile) {
  vm.handleChange({
    file,
    fileList: [file],
  } as UploadChangeParam);
}
