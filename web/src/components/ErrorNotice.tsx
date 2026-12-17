import { ApiError, errorMessage } from '../api/errors';

/**
 * Shows a failed request. For server errors it also shows the API's traceId: a user can send
 * it to support, and it finds every log line and SQL query for that exact request.
 */
export function ErrorNotice({ error }: { error: unknown }) {
  if (!error) return null;

  const reference = error instanceof ApiError && error.isServerError ? error.traceId : undefined;

  return (
    <div className="notice notice-error" role="alert">
      <span>{errorMessage(error)}</span>
      {reference && (
        <span className="notice-reference">
          Reference: <code>{reference}</code>
        </span>
      )}
    </div>
  );
}
