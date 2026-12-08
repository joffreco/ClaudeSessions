# Example consigne (COM-611, comunik-reporter, 2026-12-04)

Body of `bp-02-queues`, as deposited with `consigne put --title "bp-02 queues once" --id bp-02-queues`. The traces it names (`[BP-02] …`) and the forcing line (`[BP-02] forced alive`) were added to the working tree only, after the clean change-set was staged, and removed at the close with `git checkout --`.

````markdown

Une passe `queues --once` du widget feed réécrit le document de chaque file surveillée par la seule voie qui reste (le post-hook du consumer est retiré) : `SET` puis `PUBLISH` d'une clé (comunik-reporter, branche `hotfix/COM-611-single-widget-writer`, COM-611). Pas de breakpoint : des traces `[BP-02]` temporaires prouvent le passage, et Claude les lit avec le `MONITOR` du Redis local des widgets.

À lancer moins de 20 min après bp-01 : la liste des files surveillées que la passe d'horaire publie expire après 20 min. La dernière trame locale de la file 6298 date du 1er décembre ; une ligne temporaire (`[BP-02] forced alive`) fait juger le flux vivant, sinon rien ne s'écrit.

## Geste

- [ ] Lancer la configuration de débogage (elle s'arrête seule après une passe) :
  ```text
  Widgetfeed: queues once
  ```

## Ce que Claude vérifie

- le wiring construit le publisher sans l'ensemble des files surveillées : trace `[BP-02] publisher built from membership and store only` (`widgetfeed_wiring.py:261`) ;
- le refresh publie la file : trace `[BP-02] refresh published f3dc5e0f-d7f4-433b-a017-435868433f81|6298` (`queue_refresh.py:110`) ;
- le publisher écrit sans `frame_at`, `as_of` à l'heure de la passe : trace `[BP-02] publish … as_of <maintenant>` (`queue_frame_publisher.py:35`) ;
- le store écrit une seule clé : trace `[BP-01..03] _write SET+PUBLISH widgets:queue:f3dc5e0f-d7f4-433b-a017-435868433f81:6298`, et dans `MONITOR` le `SET` puis le `PUBLISH` de cette clé, sans `EVALSHA` ni clé annexe.

- [ ] Cocher cette étape : Claude lit les traces `[BP-02]` et le `MONITOR`. <!-- callback -->
````
