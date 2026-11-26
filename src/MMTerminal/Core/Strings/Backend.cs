namespace MMTerminal.Core;

internal static partial class Strings
{
    internal static readonly (string, string, string)[] Backend =
    [
        // Terminal/ShellProfiles
        ("Prompt de Comando", "Prompt dei comandi", "Command Prompt"),
        ("Linux local (BusyBox)", "Linux locale (BusyBox)", "Local Linux (BusyBox)"),

        // Terminal/TerminalView, PtyBackend
        ("[processo encerrado]", "[processo terminato]", "[process exited]"),
        ("[processo encerrado (código {0})]", "[processo terminato (codice {0})]", "[process exited (code {0})]"),
        ("Não foi possível iniciar: {0}", "Impossibile avviare: {0}", "Could not start: {0}"),

        // Terminal/SshBackend
        ("Conectando a {0}:{1}…", "Connessione a {0}:{1}…", "Connecting to {0}:{1}…"),
        ("Acesso negado.", "Accesso negato.", "Access denied."),
        ("[conexão perdida — o servidor não responde]", "[connessione persa — il server non risponde]", "[connection lost — the server is not responding]"),
        ("[conexão perdida: {0}]", "[connessione persa: {0}]", "[connection lost: {0}]"),
        ("[sessão encerrada] R reconecta · Ctrl+D fecha a aba", "[sessione terminata] R riconnette · Ctrl+D chiude la scheda", "[session ended] R reconnects · Ctrl+D closes the tab"),
        ("A senha salva no cofre não funcionou. Atualizar com a que você digitou? (s/n) ", "La password salvata nella cassaforte non ha funzionato. Aggiornarla con quella digitata? (s/n) ", "The password saved in the vault did not work. Update it with the one you typed? (y/n) "),
        ("Salvar esta senha no cofre do Mᴹ Terminal? (s/n) ", "Salvare questa password nella cassaforte di Mᴹ Terminal? (s/n) ", "Save this password in the Mᴹ Terminal vault? (y/n) "),
        ("Senha salva no cofre.", "Password salvata nella cassaforte.", "Password saved in the vault."),
        ("Não foi possível salvar no cofre: {0}", "Impossibile salvare nella cassaforte: {0}", "Could not save to the vault: {0}"),
        ("Passphrase da chave \"{0}\": ", "Passphrase della chiave \"{0}\": ", "Passphrase for key \"{0}\": "),
        ("Passphrase incorreta.", "Passphrase errata.", "Wrong passphrase."),
        ("Primeira conexão com {0}:{1}.", "Prima connessione a {0}:{1}.", "First connection to {0}:{1}."),
        ("Chave do servidor: {0}", "Chiave del server: {0}", "Server key: {0}"),
        ("Confiar nesta chave e continuar? (s/n) ", "Considerare attendibile questa chiave e continuare? (s/n) ", "Trust this key and continue? (y/n) "),
        ("@@@ ATENÇÃO: A CHAVE DO SERVIDOR MUDOU! @@@", "@@@ ATTENZIONE: LA CHIAVE DEL SERVER È CAMBIATA! @@@", "@@@ WARNING: THE SERVER KEY HAS CHANGED! @@@"),
        ("Isso pode ser uma reinstalação do servidor — ou alguém interceptando a conexão.", "Potrebbe trattarsi di una reinstallazione del server — o di qualcuno che intercetta la connessione.", "This may be a server reinstall — or someone intercepting the connection."),
        ("Nova chave: {0}", "Nuova chiave: {0}", "New key: {0}"),
        ("Digite \"aceitar\" para substituir a chave salva (Enter cancela): ", "Digita \"accetta\" per sostituire la chiave salvata (Invio annulla): ", "Type \"accept\" to replace the saved key (Enter cancels): "),
        ("aceitar", "accetta", "accept"),
        ("Conexão cancelada: chave do servidor não confiada.", "Connessione annullata: chiave del server non attendibile.", "Connection cancelled: server key not trusted."),
        ("Host não encontrado (DNS).", "Host non trovato (DNS).", "Host not found (DNS)."),
        ("Conexão recusada — a porta está fechada?", "Connessione rifiutata — la porta è chiusa?", "Connection refused — is the port closed?"),
        ("Tempo esgotado ao conectar.", "Timeout durante la connessione.", "Connection timed out."),
        ("Falha na autenticação.", "Autenticazione non riuscita.", "Authentication failed."),
        ("Conexão encerrada pelo servidor: {0}", "Connessione chiusa dal server: {0}", "Connection closed by the server: {0}"),

        // Rdp/RdpView
        ("Reconectar (R)", "Riconnetti (R)", "Reconnect (R)"),
        ("Fechar aba (Ctrl+D)", "Chiudi scheda (Ctrl+D)", "Close tab (Ctrl+D)"),
        ("Cliente RDP indisponível", "Client RDP non disponibile", "RDP client unavailable"),
        ("Não foi possível carregar o controle de Área de Trabalho Remota do Windows (mstscax.dll).", "Impossibile caricare il controllo Desktop remoto di Windows (mstscax.dll).", "Could not load the Windows Remote Desktop control (mstscax.dll)."),
        ("Controle {0} não inicializou.", "Il controllo {0} non si è inizializzato.", "Control {0} did not initialize."),
        ("Nenhum controle RDP disponível.", "Nessun controllo RDP disponibile.", "No RDP control available."),
        ("Entrar em {0}", "Accedi a {0}", "Sign in to {0}"),
        ("Conexão cancelada", "Connessione annullata", "Connection cancelled"),
        ("Conectando a {0}…", "Connessione a {0}…", "Connecting to {0}…"),
        ("Falha ao conectar", "Connessione non riuscita", "Connection failed"),
        ("Usuário ou senha incorretos", "Nome utente o password errati", "Wrong username or password"),
        ("Sessão encerrada", "Sessione terminata", "Session ended"),
        ("Conexão encerrada", "Connessione chiusa", "Connection closed"),
        ("Erro no cliente RDP", "Errore del client RDP", "RDP client error"),
        ("Código {0}.", "Codice {0}.", "Code {0}."),
        ("(código {0})", "(codice {0})", "(code {0})"),

        // App
        ("O Microsoft Edge WebView2 Runtime não foi encontrado.", "Microsoft Edge WebView2 Runtime non è stato trovato.", "Microsoft Edge WebView2 Runtime was not found."),
        ("Ele já vem no Windows 11; no Windows 10 instale-o pelo site da Microsoft (\"WebView2 Runtime\").", "È già incluso in Windows 11; su Windows 10 installalo dal sito Microsoft (\"WebView2 Runtime\").", "It comes with Windows 11; on Windows 10 install it from the Microsoft website (\"WebView2 Runtime\")."),
        ("Mᴹ Terminal — erro", "Mᴹ Terminal — errore", "Mᴹ Terminal — error"),
    ];
}
