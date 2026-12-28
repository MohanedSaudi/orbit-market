import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  signal,
} from '@angular/core';
import { LocaleService } from '@orbit-web/shared/i18n';
import { catchError, of, take } from 'rxjs';
import { StorefrontAdsApiClient } from './ads.api';
import { AdSlotCode, PlacementBookingDto } from './ads.models';
import { ADS_TRANSLATIONS } from './ads.translations';
import { SponsoredBadgeComponent } from './sponsored-badge.component';

@Component({
  selector: 'orbit-ad-banner-slot',
  standalone: true,
  imports: [SponsoredBadgeComponent],
  templateUrl: './ad-banner-slot.component.html',
  styleUrl: './ad-banner-slot.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdBannerSlotComponent {
  private readonly api = inject(StorefrontAdsApiClient);
  private readonly localeService = inject(LocaleService);

  readonly slotCode = input.required<AdSlotCode>();

  protected readonly copy = computed(
    () => ADS_TRANSLATIONS[this.localeService.locale()],
  );

  protected readonly banners = signal<readonly PlacementBookingDto[]>([]);

  constructor() {
    effect((onCleanup) => {
      const code = this.slotCode().trim();
      if (!code) {
        this.banners.set([]);
        return;
      }

      const sub = this.api
        .getActivePlacements(code)
        .pipe(
          take(1),
          catchError(() => of([] as readonly PlacementBookingDto[])),
        )
        .subscribe((items) => {
          const active = items.filter(
            (item) =>
              item.status === 'Active' &&
              typeof item.creativeUrl === 'string' &&
              item.creativeUrl.trim().length > 0,
          );
          this.banners.set(active);
        });
      onCleanup(() => sub.unsubscribe());
    });
  }
}
