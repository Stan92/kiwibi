import { Component, input } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { SchemeCode } from '../../core/guides';
import { mark } from '../../core/translation';

/** Les schémas des guides. Leurs couleurs viennent de la charte et leurs mots sont traduits ; un lecteur d'écran en lit la description. */
@Component({
  selector: 'kiwibi-scheme',
  imports: [TranslatePipe],
  host: { class: 'kb-scheme' },
  template: `
    @switch (code()) {
      @case ('zigbee') {
        <svg class="wide" viewBox="0 0 760 150" role="img" [attr.aria-label]="chain | translate">
          <circle class="box" cx="60" cy="62" r="32" /><path class="line" d="M46 62l7-10 7 10 7-10 7 10M49 98h22M53 104h14" /><text x="60" y="124">{{ 'Ampoule' | translate }}</text>
          <path class="air" d="M104 62H206" /><text class="soft" x="155" y="44">{{ 'radio Zigbee' | translate }}</text>
          <rect class="box" x="216" y="46" width="62" height="32" rx="6" /><path class="line" d="M232 46V20" /><text x="247" y="124">{{ 'Antenne USB' | translate }}</text>
          <path class="line" d="M278 62h66" /><text class="soft" x="311" y="44">{{ 'rallonge' | translate }}</text>
          <rect class="box" x="346" y="34" width="92" height="56" rx="8" /><circle class="blue" cx="362" cy="50" r="4" /><text x="392" y="124">{{ 'Petit ordinateur' | translate }}</text>
          <text class="soft" x="392" y="142">{{ 'toujours allumé' | translate }}</text>
          <path class="line" d="M438 62h84" /><rect class="box" x="524" y="46" width="70" height="32" rx="6" /><text x="559" y="124">{{ 'Votre box' | translate }}</text>
          <path class="line" d="M594 62h60" /><text class="soft" x="624" y="44">{{ 'chiffré' | translate }}</text>
          <rect class="ours" x="656" y="34" width="84" height="56" rx="10" /><text x="698" y="67">Kiwibi</text>
        </svg>
        <svg class="tall" viewBox="0 0 300 400" role="img" [attr.aria-label]="chain | translate">
          <circle class="box" cx="60" cy="36" r="26" /><path class="line" d="M49 36l5-8 6 8 6-8 5 8M51 66h18M54 71h12" /><text class="left" x="112" y="41">{{ 'Ampoule' | translate }}</text>
          <path class="air" d="M60 80v28" /><text class="soft left" x="112" y="98">{{ 'radio Zigbee' | translate }}</text>
          <rect class="box" x="30" y="114" width="60" height="30" rx="6" /><text class="left" x="112" y="134">{{ 'Antenne USB' | translate }}</text>
          <path class="line" d="M60 144v36" /><text class="soft left" x="112" y="166">{{ 'rallonge' | translate }}</text>
          <rect class="box" x="20" y="182" width="80" height="48" rx="8" /><circle class="blue" cx="34" cy="196" r="4" /><text class="left" x="112" y="204">{{ 'Petit ordinateur' | translate }}</text>
          <text class="soft left" x="112" y="222">{{ 'toujours allumé' | translate }}</text>
          <path class="line" d="M60 230v36" /><rect class="box" x="28" y="268" width="64" height="30" rx="6" /><text class="left" x="112" y="288">{{ 'Votre box' | translate }}</text>
          <path class="line" d="M60 298v40" /><text class="soft left" x="112" y="322">{{ 'chiffré' | translate }}</text>
          <rect class="ours" x="20" y="340" width="80" height="48" rx="10" /><text x="60" y="369">Kiwibi</text>
        </svg>
      }
      @case ('camera') {
        <svg viewBox="0 0 320 250" role="img" [attr.aria-label]="'La caméra montre sa vidéo au petit ordinateur, qui envoie seulement des photos à Kiwibi' | translate">
          <rect class="part" x="8" y="8" width="304" height="122" rx="12" /><text class="soft" x="160" y="122">{{ 'chez vous' | translate }}</text>
          <rect class="box" x="26" y="34" width="68" height="44" rx="8" /><circle class="line" cx="60" cy="56" r="12" /><circle class="blue" cx="60" cy="56" r="4" /><text x="60" y="100">{{ 'Caméra' | translate }}</text>
          <path class="air" d="M102 56h94" /><text class="soft" x="149" y="40">{{ 'vidéo' | translate }}</text>
          <rect class="box" x="206" y="30" width="88" height="52" rx="8" /><circle class="blue" cx="222" cy="46" r="4" /><text x="250" y="100">{{ 'Petit ordinateur' | translate }}</text>
          <path class="line" d="M250 130v54M242 176l8 9 8-9" /><text class="soft" x="160" y="162">{{ 'photos, chiffrées' | translate }}</text>
          <rect class="ours" x="206" y="190" width="88" height="46" rx="10" /><text x="250" y="218">Kiwibi</text>
        </svg>
      }
      @case ('hub') {
        <svg viewBox="0 0 320 190" role="img" [attr.aria-label]="'Le petit ordinateur relie à Kiwibi vos appareils Zigbee, une caméra et des machines' | translate">
          <rect class="box" x="8" y="10" width="92" height="40" rx="8" /><text x="54" y="35">Zigbee</text>
          <rect class="box" x="8" y="68" width="92" height="40" rx="8" /><text x="54" y="93">{{ 'Caméra' | translate }}</text>
          <rect class="box" x="8" y="126" width="92" height="40" rx="8" /><text x="54" y="151">Modbus</text>
          <path class="line" d="M100 30c26 0 18 50 40 54M100 88h40M100 146c26 0 18-50 40-54" />
          <rect class="box" x="140" y="60" width="76" height="56" rx="8" /><circle class="blue" cx="156" cy="76" r="4" /><text x="178" y="138">{{ 'Petit ordinateur' | translate }}</text><text class="soft" x="178" y="156">{{ 'toujours allumé' | translate }}</text>
          <path class="line" d="M216 88h30" /><rect class="ours" x="246" y="62" width="68" height="52" rx="10" /><text x="280" y="93">Kiwibi</text>
        </svg>
      }
      @case ('computer') {
        <svg viewBox="0 0 320 170" role="img" [attr.aria-label]="'La carte mémoire se prépare sur votre ordinateur, puis va dans le petit ordinateur' | translate">
          <rect class="box" x="16" y="34" width="96" height="62" rx="6" /><path class="line" d="M6 108h116" /><rect class="part" x="44" y="50" width="40" height="30" rx="4" />
          <text x="64" y="134">{{ 'Votre ordinateur' | translate }}</text>
          <path class="line" d="M126 70h20M176 70h20M188 62l9 8-9 8" /><rect class="ours" x="150" y="54" width="22" height="30" rx="3" /><text class="soft" x="161" y="40">{{ 'carte mémoire' | translate }}</text>
          <rect class="box" x="208" y="40" width="96" height="58" rx="8" /><circle class="blue" cx="224" cy="56" r="4" /><path class="line" d="M240 98v12h32" />
          <text x="256" y="134">{{ 'Petit ordinateur' | translate }}</text><text class="soft" x="256" y="152">{{ 'sans écran ni clavier' | translate }}</text>
        </svg>
      }
      @case ('remote') {
        <svg viewBox="0 0 320 170" role="img" [attr.aria-label]="'Les commandes se tapent sur votre ordinateur, et s\\'exécutent dans le petit ordinateur' | translate">
          <rect class="box" x="10" y="22" width="122" height="80" rx="6" /><path class="line" d="M22 40l8 7-8 7M38 56h24" /><path class="line" d="M22 78h74" /><path class="line" d="M0 112h142" />
          <text x="71" y="136">{{ 'Vous tapez ici' | translate }}</text>
          <path class="line" d="M146 64h42M180 56l9 8-9 8" /><text class="soft" x="167" y="46">{{ 'réseau' | translate }}</text>
          <rect class="box" x="204" y="36" width="100" height="58" rx="8" /><circle class="blue" cx="220" cy="52" r="4" /><path class="line" d="M234 70h44" />
          <text x="254" y="136">{{ 'Il travaille là' | translate }}</text>
        </svg>
      }
      @case ('antenna') {
        <svg viewBox="0 0 320 240" role="img" [attr.aria-label]="'L\\'antenne au bout d\\'une rallonge, sur un port USB noir, loin du petit ordinateur et de la box' | translate">
          <text x="90" y="20">{{ 'Oui' | translate }}</text><path class="good" d="M66 14l-7 8-5-5" />
          <rect class="box" x="16" y="148" width="92" height="56" rx="8" /><rect class="dark" x="82" y="160" width="18" height="9" rx="2" /><rect class="blue" x="82" y="182" width="18" height="9" rx="2" />
          <path class="line" d="M100 164c36 0 28-54 28-82" /><rect class="part" x="114" y="46" width="28" height="36" rx="5" /><path class="line" d="M128 46V28" />
          <text class="soft" x="62" y="226">{{ 'port USB noir' | translate }}</text><text class="soft" x="76" y="118">{{ 'rallonge' | translate }}</text>
          <path class="line" d="M164 18V230" stroke-dasharray="4 6" />
          <text x="246" y="20">{{ 'Non' | translate }}</text><path class="bad" d="M212 10l10 10M222 10l-10 10" />
          <rect class="box" x="182" y="148" width="92" height="56" rx="8" /><rect class="dark" x="248" y="160" width="18" height="9" rx="2" /><rect class="blue" x="248" y="182" width="18" height="9" rx="2" />
          <rect class="part" x="266" y="172" width="36" height="28" rx="5" /><path class="line" d="M284 172v-28" /><text class="soft" x="242" y="226">{{ 'collée, port bleu' | translate }}</text>
        </svg>
      }
      @case ('paste') {
        <svg viewBox="0 0 320 180" role="img" [attr.aria-label]="'Le texte donné par Kiwibi se colle dans le fichier configuration.yaml' | translate">
          <rect class="ours" x="10" y="16" width="120" height="126" rx="10" /><text x="70" y="38">Kiwibi</text><path class="line" d="M28 58h84M28 74h60M28 90h74" /><rect class="blue" x="28" y="108" width="84" height="20" rx="4" />
          <text x="70" y="166">{{ '1. Copier' | translate }}</text>
          <path class="line" d="M140 80h34M166 72l9 8-9 8" /><rect class="box" x="188" y="16" width="122" height="126" rx="6" /><text class="soft" x="249" y="36">configuration.yaml</text>
          <rect class="ours" x="200" y="48" width="98" height="40" rx="4" /><path class="line" d="M210 62h70M210 74h48M204 106h60M204 122h44" /><text x="249" y="166">{{ '2. Coller' | translate }}</text>
        </svg>
      }
      @case ('assistant') {
        <svg viewBox="0 0 320 210" role="img" [attr.aria-label]="'Mosquitto envoie à Home Assistant comme avant, et une copie à Kiwibi' | translate">
          <rect class="box" x="10" y="70" width="92" height="44" rx="8" /><text x="56" y="97">Zigbee2MQTT</text><path class="line" d="M102 92h22M116 84l9 8-9 8" />
          <rect class="box" x="130" y="70" width="76" height="44" rx="8" /><text x="168" y="97">Mosquitto</text>
          <path class="line" d="M206 84l20-34M206 100l20 34" />
          <rect class="box" x="212" y="12" width="100" height="38" rx="8" /><text x="262" y="36">Home Assistant</text><text class="soft" x="262" y="68">{{ 'comme avant' | translate }}</text>
          <rect class="ours" x="212" y="136" width="100" height="38" rx="8" /><text x="262" y="160">Kiwibi</text><text class="soft" x="262" y="194">{{ 'une copie, chiffrée' | translate }}</text>
        </svg>
      }
      @case ('pair') {
        <svg viewBox="0 0 320 150" role="img" [attr.aria-label]="'L\\'ampoule, tout près de l\\'antenne, clignote puis apparaît dans Kiwibi' | translate">
          <circle class="box" cx="66" cy="66" r="28" /><path class="line" d="M54 66l6-10 6 10 6-10 6 10M56 99h20M60 104h12" /><path class="line" d="M66 26V14M32 40l-9-8M100 40l9-8" />
          <text x="66" y="132">{{ 'Elle clignote' | translate }}</text>
          <path class="air" d="M110 66h66" /><text class="soft" x="143" y="48">{{ 'tout près' | translate }}</text>
          <rect class="ours" x="190" y="24" width="116" height="82" rx="10" /><text x="248" y="50">{{ 'Nouvel appareil' | translate }}</text><rect class="blue" x="210" y="68" width="76" height="20" rx="4" />
          <text x="248" y="132">{{ 'Kiwibi l\\'annonce' | translate }}</text>
        </svg>
      }
      @case ('choose') {
        <svg viewBox="0 0 320 150" role="img" [attr.aria-label]="'Cochez les appareils à faire entrer dans Kiwibi, et choisissez leur pièce' | translate">
          <rect class="ours" x="30" y="10" width="260" height="130" rx="10" />
          <rect class="blue" x="48" y="28" width="18" height="18" rx="4" /><path class="tick" d="M52 37l4 4 7-8" /><path class="line" d="M78 37h70" /><rect class="box" x="196" y="26" width="76" height="22" rx="5" /><text class="soft" x="234" y="41">{{ 'Salon' | translate }}</text>
          <rect class="blue" x="48" y="66" width="18" height="18" rx="4" /><path class="tick" d="M52 75l4 4 7-8" /><path class="line" d="M78 75h52" /><rect class="box" x="196" y="64" width="76" height="22" rx="5" /><text class="soft" x="234" y="79">{{ 'Cuisine' | translate }}</text>
          <rect class="box" x="48" y="104" width="18" height="18" rx="4" /><path class="line" d="M78 113h62" />
        </svg>
      }
      @case ('wifi') {
        <svg viewBox="0 0 320 130" role="img" [attr.aria-label]="'L\\'appareil est sur votre Wi-Fi, et parle à Kiwibi par votre box' | translate">
          <rect class="box" x="10" y="26" width="62" height="56" rx="10" /><circle class="line" cx="41" cy="54" r="11" /><text x="41" y="108">{{ 'Appareil' | translate }}</text>
          <path class="air" d="M78 54h34" /><text class="soft" x="95" y="38">Wi-Fi</text>
          <rect class="box" x="118" y="38" width="56" height="32" rx="6" /><text x="146" y="108">{{ 'Votre box' | translate }}</text>
          <path class="line" d="M174 54h62" /><text class="soft" x="205" y="38">{{ 'chiffré' | translate }}</text>
          <rect class="ours" x="236" y="28" width="74" height="52" rx="10" /><text x="273" y="59">Kiwibi</text>
        </svg>
      }
      @case ('lorawan') {
        <svg viewBox="0 0 320 130" role="img" [attr.aria-label]="'Les capteurs parlent par radio à votre serveur LoRaWAN, qui transmet à Kiwibi' | translate">
          <rect class="box" x="18" y="14" width="34" height="34" rx="8" /><circle class="line" cx="35" cy="31" r="7" /><rect class="box" x="18" y="58" width="34" height="34" rx="8" /><circle class="line" cx="35" cy="75" r="7" /><text x="36" y="116">{{ 'Capteurs' | translate }}</text>
          <path class="air" d="M60 54h50" /><text class="soft" x="85" y="38">{{ 'radio' | translate }}</text>
          <rect class="box" x="116" y="36" width="64" height="36" rx="6" /><path class="line" d="M148 36V14" /><circle class="blue" cx="130" cy="54" r="4" /><text x="148" y="116">{{ 'Votre serveur' | translate }}</text>
          <path class="line" d="M180 54h56" /><text class="soft" x="208" y="38">HTTPS</text>
          <rect class="ours" x="236" y="28" width="74" height="52" rx="10" /><text x="273" y="59">Kiwibi</text>
        </svg>
      }
      @case ('hotspot') {
        <svg viewBox="0 0 320 150" role="img" [attr.aria-label]="'Votre téléphone se connecte au Wi-Fi de l\\'appareil, et lui donne celui de votre maison' | translate">
          <rect class="box" x="46" y="16" width="52" height="92" rx="8" /><path class="line" d="M58 36h28M58 50h20" /><rect class="blue" x="58" y="76" width="28" height="14" rx="3" /><text x="72" y="134">{{ 'Votre téléphone' | translate }}</text>
          <path class="air" d="M108 62h96" /><text class="soft" x="156" y="46">{{ 'son propre Wi-Fi' | translate }}</text>
          <rect class="box" x="214" y="34" width="62" height="56" rx="10" /><circle class="line" cx="245" cy="62" r="11" /><text x="245" y="134">{{ 'Appareil' | translate }}</text>
        </svg>
      }
      @case ('code') {
        <svg viewBox="0 0 320 150" role="img" [attr.aria-label]="'Ce que donne Kiwibi se copie, puis se colle dans la page de l\\'appareil' | translate">
          <rect class="ours" x="12" y="14" width="112" height="96" rx="10" /><text x="68" y="36">Kiwibi</text><rect class="box" x="26" y="48" width="84" height="18" rx="4" /><rect class="box" x="26" y="76" width="84" height="18" rx="4" /><text x="68" y="134">{{ '1. Copier' | translate }}</text>
          <path class="line" d="M136 62h40M168 54l9 8-9 8" />
          <rect class="box" x="188" y="14" width="124" height="96" rx="6" /><text class="soft" x="250" y="36">{{ 'Sa page de réglages' | translate }}</text><rect class="ours" x="204" y="48" width="92" height="18" rx="4" /><rect class="ours" x="204" y="76" width="92" height="18" rx="4" /><text x="250" y="134">{{ '2. Coller' | translate }}</text>
        </svg>
      }
      @case ('values') {
        <svg viewBox="0 0 320 130" role="img" [attr.aria-label]="'Kiwibi reçoit un message brut, et vous dites ce que chaque valeur mesure' | translate">
          <rect class="box" x="10" y="22" width="118" height="62" rx="6" /><text class="soft" x="69" y="48">tC: 21.4</text><text class="soft" x="69" y="68">rh: 48</text><text x="69" y="110">{{ 'Ce qu\\'il envoie' | translate }}</text>
          <path class="line" d="M138 53h34M164 45l9 8-9 8" />
          <rect class="ours" x="184" y="22" width="126" height="62" rx="10" /><text x="247" y="48">{{ 'Température' | translate }}</text><text x="247" y="68">{{ 'Humidité' | translate }}</text><text x="247" y="110">{{ 'Ce que lit Kiwibi' | translate }}</text>
        </svg>
      }
      @case ('plug') {
        <svg viewBox="0 0 320 130" role="img" [attr.aria-label]="'La prise envoie ses mesures à Kiwibi, et Kiwibi l\\'allume ou l\\'éteint si vous le permettez' | translate">
          <circle class="box" cx="56" cy="54" r="32" /><circle class="dark" cx="45" cy="54" r="4" /><circle class="dark" cx="67" cy="54" r="4" /><text x="56" y="112">{{ 'Prise' | translate }}</text>
          <path class="line" d="M100 42h100M192 34l9 8-9 8" /><text class="soft" x="150" y="28">{{ 'mesures' | translate }}</text>
          <path class="air" d="M104 70h98" /><path class="line" d="M110 62l-9 8 9 8" /><text class="soft" x="150" y="94">{{ 'si vous le permettez' | translate }}</text>
          <rect class="ours" x="214" y="18" width="92" height="72" rx="10" /><text x="260" y="44">Kiwibi</text><rect class="blue" x="240" y="58" width="40" height="20" rx="10" /><circle class="knob" cx="270" cy="68" r="7" />
        </svg>
      }
      @case ('wall') {
        <svg viewBox="0 0 320 170" role="img" [attr.aria-label]="'Une tablette au mur montre l\\'heure, les mesures et des boutons' | translate">
          <rect class="box" x="40" y="10" width="240" height="150" rx="12" />
          <rect class="ours" x="56" y="26" width="130" height="56" rx="8" /><text x="121" y="60">18:42</text>
          <rect class="part" x="198" y="26" width="66" height="56" rx="8" /><text x="231" y="59">21 °C</text>
          <rect class="part" x="56" y="94" width="66" height="50" rx="8" /><rect class="blue" x="71" y="109" width="36" height="20" rx="10" /><circle class="knob" cx="98" cy="119" r="7" />
          <rect class="part" x="134" y="94" width="130" height="50" rx="8" /><path class="line" d="M146 130l22-14 20 8 26-18 36 10" />
        </svg>
      }
      @case ('tablet') {
        <svg viewBox="0 0 320 150" role="img" [attr.aria-label]="'Le code affiché par Kiwibi se scanne ou se tape sur la tablette' | translate">
          <rect class="ours" x="14" y="14" width="106" height="94" rx="10" /><rect class="box" x="44" y="26" width="46" height="46" rx="3" /><rect class="dark" x="50" y="32" width="12" height="12" /><rect class="dark" x="72" y="32" width="12" height="12" /><rect class="dark" x="50" y="54" width="12" height="12" /><rect class="dark" x="72" y="58" width="6" height="6" />
          <text class="soft" x="67" y="94">ABCD-EFGH</text><text x="67" y="134">Kiwibi</text>
          <path class="line" d="M132 62h38M162 54l9 8-9 8" />
          <rect class="box" x="184" y="18" width="122" height="86" rx="10" /><rect class="part" x="202" y="48" width="86" height="24" rx="4" /><text class="soft" x="245" y="64">ABCD-EFGH</text><text x="245" y="134">{{ 'Tablette' | translate }}</text>
        </svg>
      }
    }
  `,
})
export class GuideScheme {
  readonly code = input.required<SchemeCode>();

  protected readonly chain = mark("L'ampoule parle par radio à l'antenne, branchée au petit ordinateur, qui parle à Kiwibi par votre box");
}
