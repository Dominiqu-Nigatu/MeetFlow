import { HttpErrorResponse } from '@angular/common/http';

export const API_URL = 'http://localhost:5080/api';

export function apiMessage(error: unknown, fallback = 'Something went wrong. Please try again.') {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) return 'Cannot reach the server. Check your connection and try again.';
    if (error.status === 429) return 'Too many attempts. Please wait a minute and try again.';
    const errors = error.error?.errors;
    if (errors && typeof errors === 'object') return Object.values(errors).join(' ');
  }
  return fallback;
}

export function apiFieldErrors(error: unknown): Record<string, string> {
  return error instanceof HttpErrorResponse && error.error?.errors ? error.error.errors : {};
}
