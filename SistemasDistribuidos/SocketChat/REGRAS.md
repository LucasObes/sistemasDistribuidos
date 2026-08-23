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

Assim, se um participante estiver indisponível, o timeout daquela conexão não impede que as mensagens sejam entregues aos outros participantes.

## Descoberta de peers

Cada participante divulga seu apelido, endereço de anúncio e porta de escuta durante o handshake.

Ao receber informações sobre novos peers, a aplicação adiciona o peer à sua lista de conhecidos e tenta estabelecer uma conexão diretamente com ele.

Quando um novo participante entra na malha, os peers já conectados compartilham seus peers conhecidos. Dessa forma, um processo que entra posteriormente pode descobrir outros participantes sem depender de um servidor central.

Não existe um coordenador ou repositório central da lista de participantes. Cada instância mantém sua própria visão da malha.
