// The same as labprog, as a Java program: which program does sing-box see for it?
import java.net.InetSocketAddress;
import java.net.Socket;

public class LabJava {
    public static void main(String[] args) throws Exception {
        String[] range = args[1].split("-");
        for (int port = Integer.parseInt(range[0]); port <= Integer.parseInt(range[1]); port++) {
            try (Socket socket = new Socket()) {
                socket.connect(new InetSocketAddress(args[0], port), 15000);
                socket.setSoTimeout(15000);
                socket.getOutputStream().write("GET /cli HTTP/1.0\r\n\r\n".getBytes());
                byte[] answer = new byte[4096];
                int count = socket.getInputStream().read(answer);
                System.out.println(args[0] + " " + port + " " + (count > 0 ? new String(answer, 0, count).replaceAll("(?s).*WAY=|;.*", "") : "no answer"));
            } catch (Exception error) {
                System.out.println(args[0] + " " + port + " error " + error);
            }
        }
    }
}
