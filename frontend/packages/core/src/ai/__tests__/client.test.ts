import type { AiHttp } from '../client.js';

import { describe, expect, it, vi } from 'vitest';

import {
  createDocumentApi,
  DOCUMENT_GENERATE_PATH,
} from '../../api/document.js';
import {
  AiApiPath,
  aiChatRunControlPath,
  aiChatRunStatePath,
  aiPushRunPath,
  aiTurnFeedbackPath,
  createAiApi,
  createAiUpload,
} from '../client.js';
import {
  aiKnowledgeChunksPath,
  aiKnowledgeContentPath,
  createAiKnowledgeApi,
} from '../knowledge.js';

interface HttpCall {
  config?: Record<string, unknown>;
  data?: unknown;
  method: 'delete' | 'get' | 'post' | 'put';
  url: string;
}

function fakeHttp() {
  const calls: HttpCall[] = [];
  const http: AiHttp = {
    delete: async <T>(url: string, config?: Record<string, unknown>) => {
      calls.push({ config, method: 'delete', url });
      return undefined as T;
    },
    get: async <T>(url: string, config?: Record<string, unknown>) => {
      calls.push({ config, method: 'get', url });
      return undefined as T;
    },
    post: async <T>(
      url: string,
      data?: unknown,
      config?: Record<string, unknown>,
    ) => {
      calls.push({ config, data, method: 'post', url });
      return undefined as T;
    },
    put: async <T>(
      url: string,
      data?: unknown,
      config?: Record<string, unknown>,
    ) => {
      calls.push({ config, data, method: 'put', url });
      return undefined as T;
    },
  };
  return { calls, http };
}

describe('createAiApi 端点与参数', () => {
  it('会话、运行控制与提案路径正确编码雪花 ID', async () => {
    const { calls, http } = fakeHttp();
    const api = createAiApi(http);

    await api.config();
    expect(calls.at(-1)).toMatchObject({
      method: 'get',
      url: AiApiPath.Config,
    });

    await api.savePreference('m1');
    expect(calls.at(-1)).toMatchObject({
      data: { modelKey: 'm1' },
      method: 'post',
      url: AiApiPath.Preference,
    });

    await api.grantConsent();
    expect(calls.at(-1)).toMatchObject({
      method: 'post',
      url: AiApiPath.Consent,
    });
    await api.revokeConsent();
    expect(calls.at(-1)).toMatchObject({
      method: 'delete',
      url: AiApiPath.Consent,
    });

    await api.confirmToolAction('a/1');
    expect(calls.at(-1)?.url).toBe(
      `${AiApiPath.ToolAction}/${encodeURIComponent('a/1')}/confirm`,
    );
    await api.cancelToolAction('a 1');
    expect(calls.at(-1)?.url).toBe(
      `${AiApiPath.ToolAction}/${encodeURIComponent('a 1')}/cancel`,
    );

    await api.listOrchestrationRuns('s1');
    expect(calls.at(-1)).toMatchObject({
      config: { params: { sessionId: 's1' } },
      method: 'get',
      url: AiApiPath.OrchestrationRuns,
    });
    await api.listOrchestrationRuns('s1', 0);
    expect(calls.at(-1)?.config).toEqual({ params: { sessionId: 's1' } });
    await api.listOrchestrationRuns('s1', 5);
    expect(calls.at(-1)?.config).toEqual({
      params: { limit: 5, sessionId: 's1' },
    });

    await api.orchestrationPending('123');
    expect(calls.at(-1)?.url).toBe(
      `${AiApiPath.OrchestrationRuns}/123/pending`,
    );
    await api.resumeOrchestration('123', 'run-key', { approved: true });
    expect(calls.at(-1)).toMatchObject({
      data: { payload: { approved: true }, runKey: 'run-key' },
      method: 'post',
      url: `${AiApiPath.OrchestrationRuns}/123/resume`,
    });

    await api.pushState('9/1');
    expect(calls.at(-1)?.url).toBe(aiPushRunPath('9/1', 'state'));
    await api.pushStop('9/1', { mode: 'graceful' });
    expect(calls.at(-1)).toMatchObject({
      data: { mode: 'graceful' },
      url: aiPushRunPath('9/1', 'stop'),
    });
    await api.pushPreempt('9/1', { message: '改' });
    expect(calls.at(-1)).toMatchObject({
      data: { message: '改' },
      url: aiPushRunPath('9/1', 'preempt'),
    });

    await api.chatRunState('r/1');
    expect(calls.at(-1)?.url).toBe(aiChatRunStatePath('r/1'));
    await api.stopChat('r/1', null);
    expect(calls.at(-1)).toMatchObject({
      data: {},
      url: aiChatRunControlPath('r/1', 'stop'),
    });
    await api.stopChat('r1', 'immediate');
    expect(calls.at(-1)?.data).toEqual({ mode: 'immediate' });
    await api.appendChatInput('r1', '补充');
    expect(calls.at(-1)).toMatchObject({
      data: { content: '补充' },
      url: aiChatRunControlPath('r1', 'input'),
    });

    await api.myQuota('m1');
    expect(calls.at(-1)?.config).toEqual({ params: { modelKey: 'm1' } });
    await api.sessionTurns('s/1', 5, 10);
    expect(calls.at(-1)).toMatchObject({
      config: { params: { beforeSeq: 5, limit: 10 } },
      url: `${AiApiPath.Session}/${encodeURIComponent('s/1')}/turns`,
    });
    await api.contextUsage('s 1');
    expect(calls.at(-1)?.url).toBe(
      `${AiApiPath.Session}/${encodeURIComponent('s 1')}/context-usage`,
    );
    await api.compactions('s1');
    expect(calls.at(-1)?.config).toEqual({ params: { limit: 50 } });
    await api.compactions('s1', 0);
    expect(calls.at(-1)?.config).toEqual({ params: undefined });
    await api.rollbackTurn('s1');
    expect(calls.at(-1)).toMatchObject({
      method: 'post',
      url: `${AiApiPath.Session}/s1/rollback`,
    });
    await api.deleteSession('s/1');
    expect(calls.at(-1)).toMatchObject({
      method: 'delete',
      url: `${AiApiPath.Session}/${encodeURIComponent('s/1')}`,
    });
  });

  it('反馈读写与筛选参数组装', async () => {
    const { calls, http } = fakeHttp();
    const api = createAiApi(http);
    const payload = { comment: null, rating: 'good' as const, reasonTags: [] };

    await api.setTurnFeedback('s1', 3, payload);
    expect(calls.at(-1)).toMatchObject({
      data: payload,
      method: 'put',
      url: aiTurnFeedbackPath('s1', 3),
    });
    await api.clearTurnFeedback('s1', 3);
    expect(calls.at(-1)).toMatchObject({
      method: 'delete',
      url: aiTurnFeedbackPath('s1', 3),
    });

    await api.feedbackOverview();
    expect(calls.at(-1)?.config).toEqual({ params: { days: 7 } });
    await api.feedbackOverview(30);
    expect(calls.at(-1)?.config).toEqual({ params: { days: 30 } });

    await api.feedbackList();
    expect(calls.at(-1)?.config).toEqual({
      params: { pageNum: 1, pageSize: 20 },
    });
    await api.feedbackList({
      agentId: 5,
      beginTime: '2026-01-01',
      days: 7,
      endTime: '2026-01-31',
      modelKey: 'm1',
      pageNum: 2,
      pageSize: 10,
      rating: 'bad',
      reasonTag: 'other',
    });
    expect(calls.at(-1)?.config).toEqual({
      params: {
        agentId: 5,
        beginTime: '2026-01-01',
        days: 7,
        endTime: '2026-01-31',
        modelKey: 'm1',
        pageNum: 2,
        pageSize: 10,
        rating: 'bad',
        reasonTag: 'other',
      },
    });
  });

  it('上传使用 FormData 并按进度回调裁剪到 0-100', async () => {
    const { calls, http } = fakeHttp();
    const upload = createAiUpload(http);
    const progress: number[] = [];
    await upload(new File(['x'], 'a.txt'), (percent) => progress.push(percent));
    const call = calls.at(-1);
    expect(call).toMatchObject({
      method: 'post',
      url: AiApiPath.Attachment,
    });
    expect(call?.data).toBeInstanceOf(FormData);
    const onUploadProgress = (
      call?.config as
        | undefined
        | {
            onUploadProgress?: (event: {
              loaded: number;
              total?: number;
            }) => void;
          }
    )?.onUploadProgress;
    onUploadProgress?.({ loaded: 5, total: 10 });
    onUploadProgress?.({ loaded: 5 });
    onUploadProgress?.({ loaded: 20, total: 10 });
    expect(progress).toEqual([50, 100]);

    const custom = vi.fn().mockResolvedValue({
      fileName: '原生.txt',
      ossId: '1',
      url: 'https://cdn/native',
    });
    const customHttp = fakeHttp();
    const api = createAiApi(customHttp.http, custom);
    const file = new File(['x'], 'native.txt');
    const onProgress = vi.fn();
    await api.upload(file, onProgress);
    expect(custom).toHaveBeenCalledWith(file, onProgress);
    expect(customHttp.calls).toHaveLength(0);
  });
});

describe('知识库与文档端点客户端', () => {
  it('知识库目录、详情、文档与分段参数透传并编码标识', async () => {
    const { calls, http } = fakeHttp();
    const api = createAiKnowledgeApi(http);

    await api.list({ pageNum: 0, pageSize: 0 }, '');
    expect(calls.at(-1)?.config).toEqual({ params: {} });
    await api.list({ pageNum: 1, pageSize: 10 }, '关键词');
    expect(calls.at(-1)).toMatchObject({
      config: { params: { keyword: '关键词', pageNum: 1, pageSize: 10 } },
      url: '/ai/knowledge/catalog',
    });

    await api.detail('k/1');
    expect(calls.at(-1)?.url).toBe(
      `/ai/knowledge/catalog/${encodeURIComponent('k/1')}`,
    );
    await api.documents('k1', { pageNum: 2 });
    expect(calls.at(-1)).toMatchObject({
      config: { params: { pageNum: 2 } },
      url: `/ai/knowledge/catalog/k1/documents`,
    });
    await api.chunks('k1', 'd/1', { chunkId: 'c1', keyword: 'kw', pageNum: 1 });
    expect(calls.at(-1)).toMatchObject({
      config: {
        params: { chunkId: 'c1', keyword: 'kw', pageNum: 1 },
      },
      url: aiKnowledgeChunksPath('k1', 'd/1'),
    });

    expect(aiKnowledgeContentPath('a/b', 'c+d')).toBe(
      `/ai/knowledge/${encodeURIComponent('a/b')}/documents/${encodeURIComponent('c+d')}/content`,
    );
  });

  it('文档生成与 AI 客户端共用同一端点与载荷', async () => {
    const { calls, http } = fakeHttp();
    const documentApi = createDocumentApi(http);
    const payload = {
      format: 'docx' as const,
      markdown: '# 标题',
      title: '标题',
    };
    await documentApi.generate(payload);
    expect(calls.at(-1)).toMatchObject({
      data: payload,
      method: 'post',
      url: DOCUMENT_GENERATE_PATH,
    });

    const api = createAiApi(http);
    await api.generateDocument(payload);
    expect(calls.at(-1)).toMatchObject({
      data: payload,
      method: 'post',
      url: DOCUMENT_GENERATE_PATH,
    });
  });
});
