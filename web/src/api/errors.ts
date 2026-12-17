/** RFC 9457 Problem Details, exactly as the API returns them. */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  code?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}

/**
 * Every failed API call becomes an ApiError. The UI switches on `code` (stable),
 * never on the English `detail` text (which may change).
 */
export class ApiError extends Error {
  readonly status: number;
  readonly code: string | undefined;
  readonly traceId: string | undefined;
  readonly fieldErrors: Record<string, string[]>;

  constructor(status: number, problem: ProblemDetails, retryAfterSeconds?: number) {
    super(messageFor(status, problem, retryAfterSeconds));
    this.name = 'ApiError';
    this.status = status;
    this.code = problem.code;
    this.traceId = problem.traceId;
    this.fieldErrors = problem.errors ?? {};
  }

  /** Server-side failures: show a reference the user can give to support. */
  get isServerError(): boolean {
    return this.status >= 500;
  }
}

// Only where the UI can say something more helpful than the API's own message.
const friendlier: Record<string, string> = {
  'auth.invalid_credentials':
    'Wrong email or password. After 5 failed attempts the account is locked for 15 minutes.',
  'auth.email_taken': 'An account with this email already exists. Try logging in instead.',
  'auth.password_too_short': 'Use at least 12 characters. A short sentence works well.',
  'auth.session_invalid': 'Your session ended. Please log in again.',
};

function messageFor(status: number, problem: ProblemDetails, retryAfterSeconds?: number): string {
  if (problem.code && friendlier[problem.code]) return friendlier[problem.code]!;
  if (status === 429) return `Too many attempts. Please wait ${retryAfterSeconds ?? 60} seconds and try again.`;
  if (status >= 500) return 'Something went wrong on our side. Please try again in a moment.';
  if (problem.errors) return Object.values(problem.errors).flat().join(' ');
  return problem.detail ?? problem.title ?? 'The request failed.';
}

export function errorMessage(error: unknown): string {
  if (error instanceof ApiError) return error.message;
  return 'Could not reach the server. Check your connection and try again.';
}
