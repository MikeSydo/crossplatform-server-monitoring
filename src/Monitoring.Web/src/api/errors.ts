/** Error raised for a non-2xx response or a failed request. Status 0 means the network failed. */
export class ApiError extends Error {
  readonly status: number;
  readonly code: string;

  constructor(status: number, code: string, message: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
  }

  get isNotFound(): boolean {
    return this.status === 404;
  }
}

interface ProblemBody {
  code?: unknown;
  detail?: unknown;
  title?: unknown;
}

/** Builds an ApiError from a ProblemDetails body with a `code` extension, as the backend returns. */
export async function errorFromResponse(response: Response): Promise<ApiError> {
  let body: ProblemBody = {};
  try {
    body = (await response.json()) as ProblemBody;
  } catch {
    // The body is empty or not JSON. The status alone describes the error.
  }

  const code = typeof body.code === 'string' ? body.code : `http_${response.status}`;
  const message =
    typeof body.detail === 'string'
      ? body.detail
      : typeof body.title === 'string'
        ? body.title
        : `Request failed with status ${response.status}`;
  return new ApiError(response.status, code, message);
}
