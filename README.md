# Maskinporten systembruker demoklient (.NET)

Dette prosjektet viser en enkel .NET 8-konsollapplikasjon som genererer en klient-påstand (JWT) for systembruker-flyten og henter et tilgangstoken fra Maskinporten. Koden speiler eksemplene fra [TheTechArch/altinn-systemuser](https://github.com/TheTechArch/altinn-systemuser) og dokumentasjonen fra Digdir. Klienten er ment som en generell mal som kan brukes av flere; eksemplene i README tar utgangspunkt i scope for avfallsdeklarering.

## Forutsetninger
- .NET 8 SDK installert.
- En systembruker registrert hos Digdir med tildelt scope (f.eks. `miljodirektoratet:avfallsdeklarering:produsent`, `miljodirektoratet:avfallsdeklarering:mottak`).
  - Om man kjører konsollapplikasjonen uten MASKINPORTEN_SYSTEMUSER_ORGANIZATION genereres token uten systembruker.
- En privatnøkkel (PEM), gjerne passordbeskyttet, som samsvarer med klientkonfigurasjonen i Maskinporten.

## Kom i gang
1. Installer avhengigheter (automatisk del av `dotnet build`/`dotnet run`):
   ```bash
   dotnet restore
   ```
2. Lag en `.env`-fil basert på `.env.example` og fyll inn verdier fra Maskinporten selvbetjening:
   ```bash
   cp .env.example .env
   ```
   - `MASKINPORTEN_CLIENT_ID`: klient-ID/issuer fra Digdir.
   - `MASKINPORTEN_SCOPE`: scopet du har registrert (f.eks. `miljodirektoratet:avfallsdeklarering:produsent`).
   - `MASKINPORTEN_AUDIENCE` og `MASKINPORTEN_TOKEN_ENDPOINT`: Maskinporten-URL-er for miljøet du tester mot (prod/QA). Dette er **ikke** URL-en til ditt API; bruk issueren fra Maskinporten (`https://maskinporten.no/` i prod, `https://test.maskinporten.no/` i QA) og tilhørende `/token`-endepunkt.
   - `MASKINPORTEN_SYSTEMUSER_ORGANIZATION`: organisasjonsnummer for systembrukeren (f.eks. `991825827`).
   - `PRIVATE_KEY_PATH`: sti til PEM-filen for klientens nøkkel.
   - `PRIVATE_KEY_PASSWORD`: passord hvis nøkkelen er kryptert.
   - `PRIVATE_KEY_KID`: (valgfritt) key ID som matcher Maskinporten-innstillingene.
3. Kjør klienten for å hente token:
   ```bash
   dotnet run -- --output pretty
   ```
   Bruk `--output json` for kompakt, uformaterte JSON-svar.

## Hvordan det fungerer
1. **Last miljøvariabler**: appen laster `.env` automatisk hvis den finnes, og krever minst `MASKINPORTEN_CLIENT_ID`, `MASKINPORTEN_SCOPE` og `PRIVATE_KEY_PATH`.
2. **Bygg JWT-påstand**: privatnøkkelen lastes fra PEM (med eller uten passord), og det signeres en JWT med RS256. Headeren får `kid` hvis den er satt.
3. **Bytt påstand mot token**: klienten poster `client_assertion` til `MASKINPORTEN_TOKEN_ENDPOINT` og returnerer JSON-responsen.

## Feilsøking
- Programmet stopper med en forklarende feilmelding hvis nødvendige miljøvariabler mangler eller nøkkelfilen ikke finnes.
- HTTP-feil fra Maskinporten vises med statuskode og responsinnhold for enkel debugging.
