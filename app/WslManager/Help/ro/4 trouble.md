# Când un Linux nu pornește

Lista spune care și de ce, iar butonul de lângă el duce la pasul următor. Fișierele tale sunt pe discul lui și rămân acolo.

## Verifică totul dintr-odată

**Stare**, sus, verifică pe rând WSL, discurile, spațiul liber, pornirea, contul și internetul. Fiecare parte care are nevoie de tine spune de ce și are butonul care ajută. Verificarea pornește un singur Linux și nu schimbă nimic.

## Unitatea lui nu este conectată

Conectează unitatea. Pagina observă singură, și atunci când unitatea are acum altă literă.

## Discul lui a fost șters

Cât timp este în coșul de reciclare din Windows, poate reveni. Aplicația spune asta și deschide coșul. Restaurează-l de acolo și este din nou la locul lui. **Stare** arată fiecare disc din coșul de reciclare, și pe cele pe care nu le poate citi nimeni, la **Discuri care nu pot fi folosite așa cum sunt**.

## Unitatea lui este plină

Fă loc pe ea sau mută acel Linux pe altă unitate. **Micșorează** dă înapoi spațiul de care Linux nu mai are nevoie.

## Se oprește la pornire sau nu răspunde

**Arată de ce** spune ce raportează Linux. **Încheie-l și pornește-l din nou** închide ce a rămas din el și îl pornește din nou. Se încheie și programele care mai rulează în el.

## Este de felul vechi

WSL 1 păstra Linux ca un folder cu fișiere. **Convertește-l** îi dă un disc, ca celorlalte. Durează câteva minute, iar fișierele tale rămân cum sunt.

## Windows și Linux nu ajung unul la celălalt

**Stare** arată rețeaua WSL. Când cea obișnuită nu pornește, WSL ia una de înlocuire, iar unele conexiuni se întrerup. Alege acolo **Repară rețeaua…**. Windows îți cere permisiunea și repornește serviciul acestei rețele, iar înainte se închide tot ce este deschis în Linux. Dacă rețeaua de înlocuire rămâne, aplicația oferă o repornire a Windows. Alege **Repornire**, nu **Închidere**: la **Închidere** Windows păstrează părți din el pentru următoarea pornire.

## Nu pornește niciun Linux sau WSL lipsește

În meniul de deasupra listei alege **Versiunea WSL și repararea…**, apoi **Repară-l…**. WSL este pus la loc așa cum era. Sistemele tale Linux rămân pe discurile lor.

## Windows nu lasă aplicația într-un folder

Protecția Windows împotriva ransomware ține unele foldere închise pentru programele pe care nu le cunoaște. Mesajul duce la pagina din Windows unde permiți WSL Manager. Apoi încearcă din nou.

## Un Linux a devenit lent sau dezordonat

**Ia-o de la capăt cu fișierele tale…** din meniul lui face un Linux nou lângă el. Alegi ce fișiere și programe vin cu tine. Cel vechi rămâne până îl elimini.

## Nu ajută nimic

[Revino la o copie de siguranță](backup). Dacă ceri ajutorul cuiva, creează fișierul din **Setări**, **Un fișier pentru cine te ajută**. Spune ce nu a mers și nu conține niciun fișier al tău.
