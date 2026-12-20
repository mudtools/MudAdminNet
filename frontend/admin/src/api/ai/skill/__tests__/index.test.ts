import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  aiSkillBindInfo,
  aiSkillCreateVersion,
  aiSkillInfo,
  aiSkillList,
  aiSkillMetrics,
  aiSkillReferences,
  aiSkillRemove,
  aiSkillRemoveVersions,
  aiSkillResourceContent,
  aiSkillRollback,
  aiSkillSetStatus,
  aiSkillUpload,
  aiSkillVersionDetail,
  aiSkillVersionDownloadUrl,
  aiSkillVersions,
} from '../index';

const { del, get, post, put } = vi.hoisted(() => ({
  del: vi.fn(),
  get: vi.fn(),
  post: vi.fn(),
  put: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: {
    http: {
      delete: del,
      get,
      post,
      put,
    },
  },
}));

beforeEach(() => {
  vi.clearAllMocks();
});

describe('AI 技能接口', () => {
  it('列表查询走 /ai/skill/list 并透传筛选参数', async () => {
    const params = {
      name: 'report',
      params: { beginTime: '2026-01-01', endTime: '2026-02-01' },
      status: '0' as const,
    };

    await aiSkillList(params);

    expect(get).toHaveBeenCalledWith('/ai/skill/list', { params });
  });

  it('技能详情与版本历史按技能 ID 定位', async () => {
    await aiSkillInfo('501');
    await aiSkillVersions('501');

    expect(get).toHaveBeenNthCalledWith(1, '/ai/skill/501');
    expect(get).toHaveBeenNthCalledWith(2, '/ai/skill/501/versions');
  });

  it('版本详情、下载与文本资源预览按版本 ID 定位', async () => {
    await aiSkillVersionDetail('701');
    await aiSkillVersionDownloadUrl('701');
    await aiSkillResourceContent('701', 'assets/template.csv');

    expect(get).toHaveBeenNthCalledWith(1, '/ai/skill/versions/701');
    expect(get).toHaveBeenNthCalledWith(2, '/ai/skill/versions/701/download');
    expect(get).toHaveBeenNthCalledWith(3, '/ai/skill/versions/701/resources', {
      params: { path: 'assets/template.csv' },
    });
  });

  it('指标查询按半开区间透传 params 且缺省不下发', async () => {
    await aiSkillMetrics('501');
    await aiSkillMetrics('501', {
      params: { beginTime: '2026-01-01', endTime: '2026-02-01' },
    });

    expect(get).toHaveBeenNthCalledWith(1, '/ai/skill/501/metrics', {
      params: undefined,
    });
    expect(get).toHaveBeenNthCalledWith(2, '/ai/skill/501/metrics', {
      params: { beginTime: '2026-01-01', endTime: '2026-02-01' },
    });
  });

  it('引用影响面与绑定解析使用技能终态端点', async () => {
    await aiSkillReferences('501');
    await aiSkillBindInfo(['701', '702']);

    expect(get).toHaveBeenCalledWith('/ai/skill/501/references');
    expect(post).toHaveBeenCalledWith('/ai/skill/bind-info', {
      versionIds: ['701', '702'],
    });
  });

  it('上传使用 multipart 表单且字段名为 file 与可选 changeNote', async () => {
    const file = new File(['zip'], 'skill.zip', { type: 'application/zip' });

    await aiSkillUpload(file, ' 补充模板 ');

    const form = post.mock.calls[0]?.[1] as FormData | undefined;
    expect(form?.get('file')).toBe(file);
    expect(form?.get('changeNote')).toBe('补充模板');
    expect(post.mock.calls[0]?.[0]).toBe('/ai/skill/upload');
    expect(post.mock.calls[0]?.[2]).toMatchObject({
      headers: {
        'Content-Type': 'multipart/form-data;charset=UTF-8',
      },
    });
  });

  it('编辑与回滚提交完整载荷并返回新版本详情', async () => {
    await aiSkillCreateVersion('501', {
      baseVersionId: '701',
      content: '新正文',
      description: '新描述',
      remark: '调整指令',
    });
    await aiSkillRollback('501', {
      baseVersionId: '702',
      remark: '恢复',
      targetVersionId: '701',
    });

    expect(post).toHaveBeenNthCalledWith(1, '/ai/skill/501/versions', {
      baseVersionId: '701',
      content: '新正文',
      description: '新描述',
      remark: '调整指令',
    });
    expect(post).toHaveBeenNthCalledWith(2, '/ai/skill/501/rollback', {
      baseVersionId: '702',
      remark: '恢复',
      targetVersionId: '701',
    });
  });

  it('启停提交技能 ID 与目标状态', async () => {
    await aiSkillSetStatus({ ids: ['7', '8'], status: '1' });

    expect(put).toHaveBeenCalledWith('/ai/skill/status', {
      ids: ['7', '8'],
      status: '1',
    });
  });

  it('技能与历史版本删除分别拼接逗号分隔 ID', async () => {
    await aiSkillRemove(['7', '8']);
    await aiSkillRemoveVersions(['701', '702']);

    expect(del).toHaveBeenNthCalledWith(1, '/ai/skill/7,8');
    expect(del).toHaveBeenNthCalledWith(2, '/ai/skill/versions/701,702');
  });
});
