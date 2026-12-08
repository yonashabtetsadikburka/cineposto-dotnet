# Mockup CinePosto (riferimento di design)

Questi file sono il riferimento visivo per la riprogettazione dell'interfaccia. Non sono codice da copiare:
sono mockup HTML con dati inventati (orari, sale, distanze, indirizzi mancanti, locandine segnaposto).

- Main.dc.html: Home
- Film.dc.html: dettaglio film
- Cinemas.dc.html: elenco cinema
- CinemasMap.dc.html: cinema, vista mappa (la mappa è un disegno illustrativo, non tile OpenStreetMap vere)
- *-390.dc.html: stesse pagine a 390 px (mobile)
- canvas.json: posizione delle tavole nella tela
- assets/: logo (scuro/chiaro), immagini segnaposto, mappa illustrativa

Il formato .dc.html usa un runtime proprio (<x-dc>, {{variabili}}): si legge come HTML/CSS/JS con i placeholder,
ma non si apre da solo nel browser. Per vederlo renderizzato usa il link del mockup.
I riferimenti alle immagini sono stati riscritti in assets/<nome>.svg.
