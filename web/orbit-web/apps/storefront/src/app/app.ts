import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { PortalShell } from '@orbit-web/shared/ui';

@Component({
  imports: [PortalShell, RouterOutlet],
  selector: 'orbit-root',
  templateUrl: './app.html',
  styleUrl: './app.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {}
