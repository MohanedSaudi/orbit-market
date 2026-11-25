import {
  ChangeDetectionStrategy,
  Component,
  inject,
  input,
} from '@angular/core';
import { LocaleService, TranslationKey } from '@orbit-web/shared/i18n';

@Component({
  selector: 'orbit-portal-shell',
  templateUrl: './portal-shell.html',
  styleUrl: './portal-shell.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PortalShell {
  protected readonly localeService = inject(LocaleService);

  readonly titleKey = input.required<TranslationKey>();
  readonly subtitleKey = input.required<TranslationKey>();

  protected toggleLocale(): void {
    this.localeService.toggleLocale();
  }
}
