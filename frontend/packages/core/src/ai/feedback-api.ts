import type {
  AiFeedbackOverview,
  AiFeedbackQueryFilter,
  AiFeedbackRecordItem,
  AiPageResult,
  AiTurnFeedback,
} from '@mud/contracts/ai';

import type { AiApi, AiHttp } from './client.js';

import { AiApiPath, aiTurnFeedbackPath } from './api-paths.js';

/** 反馈域端点（读写反馈与管理端统计），与对话/会话客户端分离以控制单文件职责。 */
export function createFeedbackApi(
  http: AiHttp,
): Pick<
  AiApi,
  'clearTurnFeedback' | 'feedbackList' | 'feedbackOverview' | 'setTurnFeedback'
> {
  return {
    setTurnFeedback: async (sessionId, seq, payload) =>
      await http.put<AiTurnFeedback | null>(
        aiTurnFeedbackPath(sessionId, seq),
        payload,
      ),
    clearTurnFeedback: async (sessionId, seq) =>
      await http.delete<AiTurnFeedback | null>(
        aiTurnFeedbackPath(sessionId, seq),
      ),
    feedbackOverview: async (days = 7) =>
      await http.get<AiFeedbackOverview>(AiApiPath.FeedbackOverview, {
        params: { days },
      }),
    feedbackList: async (filter?: AiFeedbackQueryFilter) => {
      const params: Record<string, unknown> = {
        pageNum: filter?.pageNum ?? 1,
        pageSize: filter?.pageSize ?? 20,
      };
      // 显式时间区间优先；未传区间时按 days 回退窗口（后端同样语义，默认 30）
      if (filter?.days != null) {
        params.days = filter.days;
      }
      if (filter?.beginTime) {
        params.beginTime = filter.beginTime;
      }
      if (filter?.endTime) {
        params.endTime = filter.endTime;
      }
      if (filter?.rating) {
        params.rating = filter.rating;
      }
      if (filter?.modelKey) {
        params.modelKey = filter.modelKey;
      }
      if (filter?.agentId !== null && filter?.agentId !== undefined) {
        params.agentId = filter.agentId;
      }
      if (filter?.reasonTag) {
        params.reasonTag = filter.reasonTag;
      }
      return await http.get<AiPageResult<AiFeedbackRecordItem>>(
        AiApiPath.FeedbackList,
        { params },
      );
    },
  };
}

export { AiApiPath, aiTurnFeedbackPath };
