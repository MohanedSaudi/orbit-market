import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import { provideRouter } from '@angular/router';
import {
  csrfAndStepUpInterceptor,
  provideOrbitAuth,
} from '@orbit-web/shared/auth';
import { provideOrbitLocale } from '@orbit-web/shared/i18n';
import { appRoutes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
    provideRouter(appRoutes),
    provideOrbitAuth({
      loginRoute: '/account/login',
      unauthorizedRedirectRoute: '/account',
    }),
    provideOrbitLocale('en'),
  ],
};
