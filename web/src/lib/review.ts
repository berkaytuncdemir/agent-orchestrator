import type { AgentMessage, ReviewResult } from '../api/types';

/** Score threshold the backend uses to accept work (Orchestrator:MinAcceptScore). */
export const ACCEPT_SCORE = 7;
export const MAX_SCORE = 10;

function isReviewResult(value: unknown): value is ReviewResult {
  if (typeof value !== 'object' || value === null) {
    return false;
  }
  const candidate = value as Partial<ReviewResult>;
  return typeof candidate.score === 'number' && typeof candidate.verdict === 'string' && typeof candidate.feedback === 'string';
}

/** Parses the Critic's structured verdict stored on a `Review` message. Returns null for anything else. */
export function parseReview(message: AgentMessage): ReviewResult | null {
  if (message.type !== 'Review' || !message.payloadJson) {
    return null;
  }
  try {
    const parsed: unknown = JSON.parse(message.payloadJson);
    if (!isReviewResult(parsed)) {
      return null;
    }
    return {
      ...parsed,
      reasoning: Array.isArray(parsed.reasoning) ? parsed.reasoning : [],
      issues: Array.isArray(parsed.issues) ? parsed.issues : [],
    };
  } catch {
    return null;
  }
}

/** Latest Critic verdict for every review step, keyed by the review step id. */
export function reviewsByStep(messages: AgentMessage[]): Map<string, ReviewResult> {
  const reviews = new Map<string, ReviewResult>();
  for (const message of messages) {
    if (message.stepId) {
      const review = parseReview(message);
      if (review) {
        reviews.set(message.stepId, review);
      }
    }
  }
  return reviews;
}
