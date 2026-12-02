/** Origin of the API. Empty means same origin (Vite proxy in development, reverse proxy in production). */
export const API_BASE_URL = (import.meta.env.VITE_API_BASE_URL ?? '').replace(/\/+$/, '');
