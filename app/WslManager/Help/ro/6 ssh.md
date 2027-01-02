# Chei SSH și servere

Cu o cheie, Linux ajunge la GitHub și la serverele tale fără parolă. Deschide pagina **SSH** sau apasă cheia din rândul unui Linux. Fiecare cont din fiecare Linux are cheile lui. Deasupra listelor alegi ale cui chei le vezi.

## Începe

**Pregătește totul dintr-o dată** face o cheie, o spune la GitHub, îți semnează commiturile și încearcă totul la sfârșit. Dacă ai deja o cheie, **Adu o cheie…** o copiază din Windows, din alt Linux sau dintr-un fișier. Originalul rămâne la locul lui.

## Cele două jumătăți ale unei chei

Jumătatea **publică** nu este un secret. O primesc GitHub și serverele. Jumătatea **privată** rămâne în Linux, iar parola ei o protejează. Nu da nimănui jumătatea privată.

## Când cere Linux parola

**Cum se deschide…** din meniul unei chei hotărăște: gata după fiecare pornire, în prima fereastră, la prima folosire sau de fiecare dată. O cheie care este gata singură are parola păstrată în același Linux. Este criptată, dar cine îți poate folosi contul Windows poate folosi atunci și cheia.

## Servere

**Adaugă un server…** îi dă serverului un nume scurt. Apoi ajung `ssh` și acel nume. Poți lipi o linie ssh întreagă, iar câmpurile se completează singure. Prima dată compară amprenta cu cea de la furnizor. Dacă se schimbă mai târziu, întreabă pe cine are grijă de server înainte să continui.

## Tuneluri

1. **Ajungi la ceva din spatele serverului** aduce o bază de date sau un site de acolo la un port al acestui PC.
2. **Arăți pe server ceva de la tine** face invers.
3. **Navighezi prin server** face un proxy pentru browser.

Un tunel poate porni odată cu Linux. Cât merge, ține Linux pornit.

## Când ceva nu merge

**Testează accesul** la un server și **Testează totul** la GitHub spun care parte nu merge. **Repară…** face din nou o jumătate publică lipsă și închide o cheie pe care o puteau citi alții. Înainte să elimini o cheie, aplicația arată ce nu va mai merge.
