import { bootstrapApplication } from '@angular/platform-browser';
import { appConfig } from './app/app.config';
import { App } from './app/app';

// La langue et ses textes sont chargés avant la première page (provideTranslation, core/translation.ts).
bootstrapApplication(App, appConfig).catch((err) => console.error(err));

