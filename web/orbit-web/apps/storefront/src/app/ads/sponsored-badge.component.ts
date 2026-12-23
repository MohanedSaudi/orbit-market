import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
} from '@angular/core';
import { LocaleService } from '@orbit-web/shared/i18n';
import { SponsoredSlotDto } from './ads.models';
import { ADS_TRANSLATIONS } from './ads.translations';

@Component({
  selector: 'orbit-sponsored-badge',
  standalone: true,
  templateUrl: './sponsored-badge.component.html',
  styleUrl: './sponsored-badge.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SponsoredBadgeComponent {
  private readonly localeService = inject(LocaleService);

  readonly slot = input<SponsoredSlotDto | null>(null);
  readonly isSponsored = input<boolean>(true);

  protected readonly copy = computed(
    () => ADS_TRANSLATIONS[this.localeService.locale()],
  );

  protected readonly isVisible = computed(() => this.isSponsored());
}
