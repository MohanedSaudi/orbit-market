import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { PortalShell } from '@orbit-web/shared/ui';
import { ImpersonationBannerComponent } from './support/impersonation-banner.component';

@Component({
  imports: [ImpersonationBannerComponent, PortalShell, RouterOutlet],
  selector: 'orbit-root',
  templateUrl: './app.html',
  styleUrl: './app.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {}
