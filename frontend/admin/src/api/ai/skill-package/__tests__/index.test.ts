import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  aiSkillPackageInfo,
  aiSkillPackageList,
  aiSkillPackageRemove,
  aiSkillPackageSetStatus,
  aiSkillPackageUpload,
} from '../index';

const { del, get, postWithMsg, put } = vi.hoisted(() => ({
  del: vi.fn(),
  get: vi.fn(),
  postWithMsg: vi.fn(),
  put: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: {
    http: {
      deleteWithMsg: del,
      get,
      postWithMsg,
      putWithMsg: put,
    },
  },
}));

beforeEach(() => {
  vi.clearAllMocks();
});

describe('AI 技能包接口', () => {
  it('列表请求保留名称与状态筛选', async () => {
    const params = { name: 'report', status: '0' as const };

    await aiSkillPackageList(params);

    expect(get).toHaveBeenCalledWith('/ai/skill-package/list', { params });
  });

  it('详情按主键定位', async () => {
    await aiSkillPackageInfo('501');

    expect(get).toHaveBeenCalledWith('/ai/skill-package/501');
  });

  it('上传使用 multipart 表单且字段名为 file', async () => {
    const file = new File(['zip'], 'skill.zip', { type: 'application/zip' });

    await aiSkillPackageUpload(file);

    const form = postWithMsg.mock.calls[0]?.[1] as FormData | undefined;
    expect(form?.get('file')).toBe(file);
    const requestOptions = postWithMsg.mock.calls[0]?.[2];
    expect(requestOptions).toMatchObject({
      headers: {
        'Content-Type': 'multipart/form-data;charset=UTF-8',
      },
    });
  });

  it('启停提交 ID 与目标状态', async () => {
    await aiSkillPackageSetStatus({ ids: ['7', '8'], status: '1' });

    expect(put).toHaveBeenCalledWith('/ai/skill-package/status', {
      ids: ['7', '8'],
      status: '1',
    });
  });

  it('删除路径拼接逗号分隔 ID 并默认携带整包作用域', async () => {
    await aiSkillPackageRemove(['7', '8']);

    expect(del).toHaveBeenCalledWith('/ai/skill-package/7,8?scope=package');
  });

  it('删除可指定单版本作用域', async () => {
    await aiSkillPackageRemove(['7'], 'version');

    expect(del).toHaveBeenCalledWith('/ai/skill-package/7?scope=version');
  });
});
