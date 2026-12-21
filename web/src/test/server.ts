import { setupServer } from 'msw/node';

/** Tests register their own handlers; an unhandled request fails the test (see setup.ts). */
export const server = setupServer();
