
import cv2

# Replace this with the actual URL from your phone app.
CAMERA_URL = "http://10.5.156.160:8080/video"

cap = cv2.VideoCapture(CAMERA_URL)

if not cap.isOpened():
    raise RuntimeError(
        "Cannot connect to phone camera. "
        "Check the IP address, URL and Wi-Fi."
    )

print("GridEye camera connected. Press Q to exit.")

try:
    while True:
        success, frame = cap.read()

        if not success:
            print("Unable to read a video frame.")
            break

        cv2.imshow("GridEye - Phone Camera", frame)

        if cv2.waitKey(1) & 0xFF == ord("q"):
            break
finally:
    cap.release()
    cv2.destroyAllWindows()
