# Políticas do Chat Distribuído

## Política de desconexão de participantes

O chat adota a política de **desconectar um participante que deixe de responder ou que impeça o envio de mensagens por tempo excessivo**.

Cada operação de envio para um participante possui um timeout de 10 segundos. O envio é realizado de forma independente para cada participante, de modo que uma conexão problemática não interrompa o envio para os demais participantes.

Quando um envio ultrapassa esse prazo, o participante é considerado indisponível. A aplicação então:

1. remove o participante da lista local de participantes;
2. encerra o socket correspondente;
3. anuncia localmente que o participante saiu;
4. continua a comunicação com os demais participantes.

Essa política foi escolhida porque o enunciado exige que um participante que pare de consumir mensagens não possa travar a conversa dos outros. A desconexão evita manter indefinidamente uma conexão que não consegue acompanhar o fluxo de mensagens e mantém a malha disponível para os demais nós.

## Heartbeat

Além do timeout de envio, cada participante recebe periodicamente uma mensagem `PING`.

O participante deve responder com `PONG`. Caso nenhum `PONG` seja recebido dentro do período definido para o heartbeat, a conexão é considerada indisponível e o participante é desconectado.

Parâmetros adotados:

- intervalo entre heartbeats: 5 segundos;
- prazo máximo sem `PONG`: 15 segundos;
- timeout de uma operação individual de envio: 10 segundos.

O heartbeat complementa o timeout de envio porque permite detectar conexões que permanecem abertas no nível TCP, mas cujo processo remoto deixou de responder.

## Envio independente

Mensagens destinadas a participantes diferentes não aguardam uma única operação de broadcast terminar para então iniciar a próxima. Cada envio é executado de forma independente.

O broadcast também não é aguardado pelo laço que lê a entrada do usuário: ao digitar uma mensagem, a aplicação dispara um envio por participante e volta imediatamente a aceitar comandos. Assim, o prazo de 10 segundos de uma conexão problemática não atrasa a entrega aos demais participantes nem bloqueia a digitação.

A ordem das mensagens dentro de uma mesma conexão é preservada: cada participante possui um semáforo próprio, e os envios para ele são serializados na ordem em que foram disparados.

O acúmulo de envios pendentes para um participante que parou de consumir não é limitado por quantidade de mensagens, e sim pelo tempo: o primeiro envio pendente estoura o prazo de 10 segundos, o participante é desconectado e o socket é descartado, o que faz os envios enfileirados atrás dele falharem imediatamente. O backlog máximo é, portanto, o tráfego gerado em 10 segundos.

## Descoberta de peers

Cada participante divulga seu apelido, endereço de anúncio e porta de escuta durante o handshake.

Ao receber informações sobre novos peers, a aplicação adiciona o peer à sua lista de conhecidos e tenta estabelecer uma conexão diretamente com ele.

Quando um novo participante entra na malha, os peers já conectados compartilham seus peers conhecidos. Dessa forma, um processo que entra posteriormente pode descobrir outros participantes sem depender de um servidor central.

Não existe um coordenador ou repositório central da lista de participantes. Cada instância mantém sua própria visão da malha.

## Saída limpa e reconexão

Quando um participante encerra com `/quit`, ele envia `LEFT` antes de fechar. Quem recebe esse aviso remove o peer **das duas listas**: da lista de participantes conectados e da lista de peers conhecidos.

A remoção da lista de peers conhecidos interrompe as tentativas periódicas de reconexão. A saída foi intencional e anunciada, então insistir em reconectar só produziria erros repetidos no console dos demais participantes.

Se esse participante voltar mais tarde, é ele quem reconecta: ao iniciar, ele discará para os peers da sua própria configuração e a malha volta a se formar pelo handshake, sem necessidade de coordenação central.
